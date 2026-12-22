import { TestPages, textOf } from '../../testing/page';
import { formOf } from '../../testing/form-of';
import { startOfDay } from './day';

const LIST = '/api/clinic/responses';
const FORM = '0193e2a0-1111-7000-8000-000000000001';
const row = (id: string, more: object = {}) => ({
  id,
  formTitle: `Form ${id}`,
  formVersion: 1,
  submittedAt: '2026-01-01T10:00:00Z',
  importantFlags: 0,
  otherFlags: 0,
  ...more,
});

const definition = formOf([
  {
    linkId: 's',
    type: 'group',
    text: 'Your skin',
    item: [
      { linkId: 'a', type: 'boolean', text: 'Any pain?' },
      { linkId: 'b', type: 'integer', text: 'How many moles?' },
      { linkId: 'c', type: 'string', text: 'Notes' },
      { linkId: 'd', type: 'open-choice', repeats: true, text: 'Medication' },
    ],
  },
]);
const timeOf = (text: string) =>
  new Date(text).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
const ID = '0193e2a0-1111-7000-8000-0000abcd1234';
const response = {
  id: ID,
  formVersionId: 'v1',
  formTitle: 'Skin',
  formVersion: 2,
  submittedAt: '2026-01-01T10:00:00Z',
  flags: [
    { linkId: 'a', severity: 'info', message: 'Has pain' },
    { linkId: 'b', severity: 'info', message: 'Counted' },
    { linkId: 'b', severity: 'important', message: 'Many moles' },
  ],
  answers: [
    {
      linkId: 's',
      item: [
        { linkId: 'a', answer: [{ valueBoolean: true }] },
        { linkId: 'b', answer: [{ valueInteger: 40 }] },
        {
          linkId: 'd',
          answer: [
            { valueCoding: { system: 'x', code: '1191', display: 'aspirin' } },
            { valueString: 'A cream' },
          ],
        },
      ],
    },
  ],
};

describe('The pages of a clinician', () => {
  let pages: TestPages;

  beforeEach(async () => {
    pages = await TestPages.create();
  });

  afterEach(() => {
    pages.finish();
  });

  const open = async (url: string) => {
    await pages.open(url);
    await pages.answer('/api/staff/session', { name: 'Kim', role: 'clinician' });
  };
  const openList = async (url = '/clinic') => {
    await open(url);
    await pages.answer('/api/forms', [{ id: FORM, title: 'Skin' }]);
  };
  const openResponse = async (body: object = response) => {
    await open(`/clinic/responses/${ID}`);
    await pages.answer(`${LIST}/${ID}`, body);
    await pages.answer('/api/form-versions/v1', definition);
  };
  const status = () => pages.element.querySelector('[role=status]')?.textContent.trim();

  it('lists forms with their flags and reviews, and adds the next page', async () => {
    await openList();
    await pages.answer(LIST, {
      items: [row('1', { importantFlags: 2, otherFlags: 1 }), row('2', { reviewedBy: 'Kim' })],
      next: 'c1',
    });
    expect(status()).toBe('The newest 2 forms');
    expect(pages.text).toContain('Not reviewed 2 important 1 for information');
    expect(pages.text).toContain('Reviewed by Kim');

    await pages.click('Show more');
    await pages.click('Show more');
    await pages.answer(`${LIST}?cursor=c1`, { items: [row('3')] });
    expect(status()).toBe('3 forms');
    expect(pages.text).not.toContain('Show more');
  });

  it('keeps the filter in the address and asks for whole days', async () => {
    await openList();
    await pages.answer(LIST, { items: [] });
    expect(status()).toBe('No patient has submitted a form yet.');

    await pages.choose('Form', FORM);
    await pages.answer(`${LIST}?form=${FORM}`, { items: [] });
    await pages.choose('Flags', 'important');
    await pages.answer(`${LIST}?form=${FORM}&flag=important`, { items: [] });
    await pages.choose('To', '2026-03-10');
    const before = startOfDay('2026-03-11') ?? '';
    await pages.answer(`${LIST}?form=${FORM}&flag=important&before=${before}`, { items: [] });

    expect(pages.url).toBe(`/clinic?form=${FORM}&flag=important&to=2026-03-10`);
    expect(status()).toBe('No submitted form matches the filter.');
  });

  it('ignores a filter in the address that makes no sense', async () => {
    await openList('/clinic?form=x&flag=red&from=yesterday&to=0002-01-01');
    await pages.answer(LIST, { items: [row('1')] });
    expect(status()).toBe('1 form');
  });

  it('drops a next page that belongs to an earlier filter', async () => {
    await openList();
    await pages.answer(LIST, { items: [row('1')], next: 'c1' });
    await pages.click('Show more');
    const late = await pages.expect(`${LIST}?cursor=c1`);
    await pages.choose('Flags', 'any');
    await pages.answer(`${LIST}?flag=any`, { items: [row('9')] });
    late.flush({ items: [row('2')] });
    await pages.settle();
    expect(status()).toBe('1 form');
    expect(pages.text).toContain('Form 9');
  });

  it('keeps the list when the next page fails', async () => {
    await openList();
    await pages.answer(LIST, { items: [row('1')], next: 'c1' });
    await pages.click('Show more');
    await pages.refuse(`${LIST}?cursor=c1`, 500);
    expect(pages.text).toContain('Form 1');
    expect(pages.text).toContain('Error ID: trace-1');
    await pages.click('Show more');
    await pages.answer(`${LIST}?cursor=c1`, { items: [row('2')] });
    expect(status()).toBe('2 forms');
    expect(pages.text).not.toContain('Error ID');
  });

  it('moves the focus to the first new entry, also after the last page', async () => {
    await openList();
    await pages.answer(LIST, { items: [row('1')], next: 'c1' });
    await pages.click('Show more');
    await pages.answer(`${LIST}?cursor=c1`, { items: [row('2')] });
    expect(document.activeElement).toBe(pages.element.querySelectorAll('li')[1]);
  });

  it('returns from a response to the same entries and the same place', async () => {
    await openList();
    await pages.answer(LIST, { items: [row('1')], next: 'c1' });
    await pages.click('Show more');
    await pages.answer(`${LIST}?cursor=c1`, { items: [row('2')], next: 'c2' });
    await pages.click('Form 2, 1 January 2026, ' + timeOf('2026-01-01T10:00:00Z'));
    await pages.answer(`${LIST}/2`, { ...response, id: '2' });
    await pages.answer('/api/form-versions/v1', definition);

    await pages.click('All submitted forms');
    await pages.answer('/api/forms', []);
    await pages.answer(LIST, { items: [row('1')], next: 'c1' });
    await pages.answer(`${LIST}?cursor=c1`, { items: [row('2')], next: 'c2' });
    expect(status()).toBe('The newest 2 forms');
    expect(document.activeElement).toBe(pages.element.querySelectorAll('li a')[1]);
  });

  it('shows a form filter that is not in the menu', async () => {
    await open(`/clinic?form=${FORM}`);
    await pages.refuse('/api/forms', 500);
    await pages.answer(`${LIST}?form=${FORM}`, { items: [] });
    const menu = pages.element.querySelector<HTMLSelectElement>('#form');
    expect(menu?.selectedOptions[0]?.textContent).toBe('One form');
  });

  it('hides the answers when somebody with another role signed in', async () => {
    await openResponse();
    await pages.click('Download as FHIR');
    await pages.refuse(`${LIST}/${ID}/fhir`, 403, 'role_not_allowed');
    expect(pages.text).toContain('Your session ended');
    expect(pages.text).not.toContain('How many moles?');
  });

  it('shows each flagged question once, the important ones first, and then all answers', async () => {
    await openResponse();
    const flagged = [...pages.element.querySelectorAll('.flagged')].map(textOf);
    expect(flagged).toEqual([
      'How many moles? 40 Important Many moles Information Counted',
      'Any pain? Yes Information Has pain',
    ]);
    const all = textOf(pages.element.querySelector('app-answer-list'));
    expect(all).toContain('Any pain? Yes How many moles? 40 Notes No answer');
    expect(pages.text).toContain('Version 2 of the form, reference ABCD1234');
    // A name without a code can be anything, so the clinician must see the difference.
    expect(all).toContain('Medication aspirin A cream (as typed, no code)');
  });

  it('marks a response as reviewed without reading it again', async () => {
    await openResponse();
    await pages.click('Mark as reviewed');
    await pages.click('Mark as reviewed');
    await pages.answer(`${LIST}/${ID}/review`, {
      reviewedAt: '2026-01-02T10:00:00Z',
      reviewedBy: 'Robin',
    });
    expect(status()).toContain('Reviewed by Robin, 2 January 2026');
    expect(document.activeElement).toBe(pages.element.querySelector('[role=status]'));
    expect(pages.text).not.toContain('Mark as reviewed');
  });

  it('says that no answer has a flag, and who reviewed', async () => {
    const reviewed = { reviewedAt: '2026-01-02T10:00:00Z', reviewedBy: 'Robin' };
    await openResponse({ ...response, ...reviewed, flags: [] });
    expect(pages.text).toContain('No answer has a flag.');
    expect(pages.text).toContain('Reviewed by Robin');
    expect(pages.text).not.toContain('Mark as reviewed');
  });

  it('downloads the export as a file', async () => {
    const files: { name: string; blob: Blob }[] = [];
    let last: Blob | undefined;
    vi.spyOn(URL, 'createObjectURL').mockImplementation((blob) => {
      last = blob as Blob;
      return 'blob:x';
    });
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      if (last) files.push({ name: this.download, blob: last });
    });
    await openResponse();
    await pages.click('Download as FHIR');
    await pages.answer(`${LIST}/${ID}/fhir`, { resourceType: 'QuestionnaireResponse' });
    vi.restoreAllMocks();
    expect(files.map(({ name }) => name)).toEqual(['response-ABCD1234.json']);
    expect(await files[0]?.blob.text()).toContain('"resourceType": "QuestionnaireResponse"');
  });

  it('tells a missing response from one that did not load', async () => {
    await open(`/clinic/responses/${ID}`);
    await pages.refuse(`${LIST}/${ID}`, 500);
    expect(pages.text).toContain('The answers did not load');
    await pages.click('Try again');
    await pages.refuse(`${LIST}/${ID}`, 404);
    expect(pages.text).toContain('This page does not exist');
  });
});

describe('startOfDay', () => {
  it('counts days and not hours, and refuses what is not a date', () => {
    const local = (text?: string) => (text ? new Date(text).toLocaleString('sv') : text);
    expect(local(startOfDay('2026-03-29'))).toBe('2026-03-29 00:00:00');
    expect(local(startOfDay('2026-03-29', 1))).toBe('2026-03-30 00:00:00');
    expect(local(startOfDay('2026-12-31', 1))).toBe('2027-01-01 00:00:00');
    // Where a day can start at one o'clock, one more hour must not appear on the next day.
    const days = Array.from({ length: 366 }, (_, day) =>
      new Date(Date.UTC(2026, 0, 1 + day)).toISOString().slice(0, 10),
    );
    for (const [index, day] of days.slice(0, -1).entries())
      expect(startOfDay(day, 1)).toBe(startOfDay(days[index + 1]));
    for (const text of [
      undefined,
      '',
      'x',
      '0202-01-01',
      '2026-13-01',
      '2026-02-30',
      '12026-01-01',
    ])
      expect(startOfDay(text)).toBeUndefined();
  });
});
