import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Editor } from '../editor';
import { StaffSession } from '../../staff/staff-session';
import { DraftItem, pinExtension } from './draft-items';

const PATH = '/api/admin/forms/f1';

/** The questions of the shared section "Medications", version 1. */
const MEDICATIONS = [{ linkId: 'takes-any', type: 'boolean', text: 'Any medication?' }];

const smoking: DraftItem = {
  linkId: 'habits',
  type: 'group',
  text: 'Habits',
  item: [
    { linkId: 'smokes', type: 'boolean', text: 'Do you smoke?' },
    { linkId: 'many', type: 'integer', text: 'How many?' },
  ],
};

/** Uses the studio through its page, as an admin does. */
describe('Studio', () => {
  let page: ComponentFixture<Editor>;
  let api: HttpTestingController;

  const element = () => page.nativeElement as HTMLElement;
  const settle = async () => {
    TestBed.tick();
    await new Promise((done) => setTimeout(done));
    TestBed.tick();
  };
  /** The name of a control, as a screen reader says it. */
  const nameOf = (control: Element) =>
    (
      control.getAttribute('aria-label') ??
      (control as HTMLInputElement).labels?.[0]?.textContent ??
      control.textContent
    )
      .replace(/\s+/g, ' ')
      .trim();
  const editor = () => element().querySelector('app-item-list') as HTMLElement;
  const preview = () => element().querySelector('app-preview') as HTMLElement;
  const find = <T extends HTMLElement>(name: string, inside: Element = element()): T => {
    const all = [...inside.querySelectorAll<T>('button, input, select, textarea')];
    const found = all.find((control) => nameOf(control) === name);
    if (!found) throw new Error(`No control "${name}" in: ${all.map(nameOf).join(' | ')}`);
    return found;
  };
  const click = async (name: string, inside?: Element) => {
    find(name, inside).click();
    await settle();
  };
  const fill = async (name: string, value: string, inside?: Element) => {
    const field = find<HTMLInputElement>(name, inside);
    field.value = value;
    field.dispatchEvent(new Event('input'));
    field.dispatchEvent(new Event('change'));
    await settle();
  };
  const choose = async (name: string, option: string, inside?: Element) => {
    const select = find<HTMLSelectElement>(name, inside);
    const index = [...select.options].findIndex(({ text }) => text.trim() === option);
    if (index < 0) throw new Error([...select.options].map(({ text }) => text).join(' | '));
    select.selectedIndex = index;
    select.dispatchEvent(new Event('change'));
    await settle();
  };
  const chosen = (name: string) =>
    find<HTMLSelectElement>(name, editor()).selectedOptions[0]?.text.trim();
  const status = () => element().querySelector('[role=status]')?.textContent;
  const open = (item: string) => click(item, editor());
  /** The last "Add" belongs to the outermost list. */
  const add = async (list: Element, type: string, text?: string) => {
    await choose('Type', type, list);
    if (text !== undefined) await fill('Text', text, list);
    await click('Add', list);
  };
  const lists = () => [...element().querySelectorAll('app-add-item')];

  async function answer(path: string, body: unknown, revision?: string): Promise<void> {
    api.expectOne(path).flush(body as object, revision ? { headers: { ETag: revision } } : {});
    await settle();
  }

  async function show(items: readonly unknown[], published: readonly unknown[] = items) {
    await answer(`${PATH}/versions`, [
      { id: 'v1', number: 1, publishedAt: '2026-01-01T00:00:00Z', active: true },
    ]);
    await answer(`${PATH}/versions/1`, { title: 'Form', item: published });
    await answer('/api/admin/sections', [
      { id: 's1', slug: 'medications', title: 'Medications', latestVersion: 2 },
    ]);
    await answer(`${PATH}/draft`, { title: 'Form', item: items }, '"1"');
  }

  /** What a save sends. */
  async function saved(): Promise<DraftItem[]> {
    await click('Save draft');
    const request = api.expectOne(`${PATH}/draft`);
    request.flush(null, { headers: { ETag: '"2"' } });
    await settle();
    return JSON.parse(
      JSON.stringify((request.request.body as { item: unknown }).item),
    ) as DraftItem[];
  }

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(HttpTestingController);
    TestBed.inject(StaffSession).staff.set({ name: 'A', role: 'admin' });
    page = TestBed.createComponent(Editor);
    document.body.append(element());
    page.componentRef.setInput('kind', 'forms');
    page.componentRef.setInput('id', 'f1');
    await settle();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    api.verify();
    element().remove();
  });

  it('builds a conditional question from an empty form', async () => {
    await show([]);
    await add(editor(), 'Section', 'Your eyes');
    const [inSection = editor()] = lists();
    await add(inSection, 'Yes or no', 'Do you wear glasses?');
    await add(lists()[0] ?? inSection, 'Several choices', 'When do you wear them?');
    expect(document.activeElement?.textContent).toContain('When do you wear them?');

    await fill('New option', 'For reading');
    await click('Add option');
    await fill('New option', 'Always');
    await click('Add option');
    const item = document.activeElement?.closest('app-item-editor') as HTMLElement;
    await click('Patients must answer this question', item);
    await click('Add a condition', item);
    expect(item.textContent).toContain('This condition is not complete');
    await choose('Question', 'Do you wear glasses?');
    expect(item.textContent).not.toContain('This condition is not complete');

    expect(await saved()).toEqual([
      {
        linkId: 'your-eyes',
        type: 'group',
        text: 'Your eyes',
        item: [
          { linkId: 'do-you-wear-glasses', type: 'boolean', text: 'Do you wear glasses?' },
          {
            linkId: 'when-do-you-wear-them',
            type: 'choice',
            text: 'When do you wear them?',
            required: true,
            repeats: true,
            enableWhen: [{ question: 'do-you-wear-glasses', operator: '=', answerBoolean: true }],
            answerOption: [
              { valueCoding: { code: 'for-reading', display: 'For reading' } },
              { valueCoding: { code: 'always', display: 'Always' } },
            ],
          },
        ],
      },
    ]);
  });

  it('adds a medication search, and only its existence is a condition', async () => {
    await show([]);
    await add(editor(), 'Section', 'Medication');
    const [inSection = editor()] = lists();
    await add(inSection, 'Medication search, several answers', 'What do you take?');
    expect(preview().querySelector('app-lookup-question')).not.toBeNull();
    await add(lists()[0] ?? inSection, 'One line of text', 'Since when?');
    const item = document.activeElement?.closest('app-item-editor') as HTMLElement;
    await click('Add a condition', item);
    await choose('Question', 'What do you take?');
    const tests = [...find<HTMLSelectElement>('Test', item).options].map(({ text }) => text.trim());
    expect(tests).toEqual(['has an answer', 'has no answer']);

    const [section] = await saved();
    expect(section?.item).toEqual([
      {
        linkId: 'what-do-you-take',
        type: 'open-choice',
        text: 'What do you take?',
        repeats: true,
        extension: [
          { url: 'https://example.org/clinic-intake/fhir/lookup-source', valueCode: 'medications' },
        ],
      },
      {
        linkId: 'since-when',
        type: 'string',
        text: 'Since when?',
        enableWhen: [{ question: 'what-do-you-take', operator: 'exists', answerBoolean: true }],
      },
    ]);
  });

  it('asks for a text before it adds anything', async () => {
    await show([]);
    await click('Add');
    expect(editor().querySelector('[role=alert]')?.textContent).toContain('Enter the text');
    expect(document.activeElement).toBe(find('Text'));
  });

  it('keeps the answers of the preview while the form changes', async () => {
    await show([smoking]);
    const many = () => preview().querySelector('#question-many');
    preview().querySelector<HTMLInputElement>('input[type=radio]')?.click();
    await open('How many? Whole number');
    await click('Add a condition');
    await choose('Question', 'Do you smoke?');
    expect(many()).not.toBeNull();
    await choose('Answer', 'No');
    expect(many()).toBeNull();
    await choose('Answer', 'Yes');
    await fill('Maximum', '60');
    const field = many() as HTMLInputElement;
    field.value = '80';
    field.dispatchEvent(new Event('input'));
    await click('Check my answers');
    expect(preview().textContent).toContain('Enter 60 or less.');
    await fill('Maximum', '90');
    expect(preview().textContent).not.toContain('or less');
    expect((many() as HTMLInputElement).value).toBe('80');
  });

  it('moves an item together with its open fields and the focus', async () => {
    await show([smoking]);
    await open('Do you smoke? Yes or no');
    await click('Move down: Do you smoke?');
    expect(document.activeElement).toBe(find('Move down: Do you smoke?'));
    expect(status()).toBe('Moved to position 2 of 2.');
    expect(find<HTMLTextAreaElement>('Text', editor()).value).toBe('Do you smoke?');
    await click('Move down: Do you smoke?');
    expect((await saved())[0]?.item?.map(({ linkId }) => linkId)).toEqual(['many', 'smokes']);
  });

  it('says who depends on an item before it removes it', async () => {
    const enableWhen = [{ question: 'smokes', operator: '=', answerBoolean: true }] as const;
    const [smokes, many] = smoking.item ?? [];
    await show([{ ...smoking, item: [smokes, { ...many, enableWhen }] }]);
    const ask = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    await click('Remove: Do you smoke?');
    expect(ask.mock.calls[0]?.[0]).toContain('“How many?” depends on it.');
    expect(element().textContent).toContain('Do you smoke?');
    await click('Remove: How many?');
    expect(ask.mock.calls[1]?.[0]).not.toContain('depends');
    await click('Remove: Do you smoke?');
    expect(JSON.stringify(await saved())).toBe(
      '[{"linkId":"habits","type":"group","text":"Habits"}]',
    );
  });

  it('shows a problem beside its item until the item changes', async () => {
    await show([smoking]);
    await click('Check');
    await answer(`${PATH}/draft/validate`, {
      errors: [
        { code: 'limit.inconsistent', linkId: 'many' },
        { code: 'item.duplicate_link_id', linkId: 'in-a-section' },
      ],
    });
    expect(editor().querySelector('.problems')?.textContent).toContain('above the maximum');
    await click('many');
    expect(document.activeElement).toBe(find('How many? Whole number'));
    await fill('Minimum', '1');
    expect(editor().querySelector('.problems')).toBeNull();
    // The other problem is not on this page, so only the list has it.
    expect(element().querySelector('[role=alert]')?.textContent).toContain('in-a-section');
    await saved();
  });

  it('says what is missing in an item with a wrong shape', async () => {
    await show([smoking]);
    await open('Do you smoke? Yes or no');
    await fill('Text', ' ', editor());
    await click('Check');
    await answer(`${PATH}/draft`, null, '"2"');
    await answer(`${PATH}/draft/validate`, {
      errors: [{ code: 'definition.shape', linkId: 'smokes' }],
    });
    expect(editor().querySelector('.problems')?.textContent.trim()).toBe('Enter a text.');
  });

  it('uses shared sections, and conditions on their questions', async () => {
    const after = { linkId: 'after', type: 'group', text: 'After' };
    const pin = { slug: 'medications', number: 1 };
    await show([
      { linkId: 'meds', type: 'group', extension: [pinExtension(pin)] },
      { ...after, item: [{ linkId: 'q', type: 'string', text: 'Which?' }] },
    ]);
    await answer('/api/admin/sections/s1/versions/1', { title: 'Medications', item: MEDICATIONS });
    expect(preview().textContent).toContain('Any medication?');
    await open('Which? One line of text');
    await click('Add a condition');
    await choose('Question', 'Any medication?');
    await open('Which? One line of text, conditional');
    expect(editor().textContent).toContain('Shown only when “Any medication?” is “Yes”');
    await open('Which? One line of text, conditional');
    await open('Medications Shared section, version 1');
    await click('Use version 2');
    await answer('/api/admin/sections/s1/versions/2', { title: 'Medications', item: [] });
    expect(chosen('Question')).toBe('Choose…');
    await add(lists().at(-1) ?? editor(), 'Shared section: Medications');
    expect((await saved()).at(-1)).toEqual({
      linkId: 'medications-section',
      type: 'group',
      extension: [pinExtension({ ...pin, number: 2 })],
    });
  });

  it('shows the other sections when a draft names a version that does not exist', async () => {
    const at = (linkId: string, number: number) => ({
      linkId,
      type: 'group',
      extension: [pinExtension({ slug: 'medications', number })],
    });
    await show([at('a', 1), at('b', 99)]);
    api.expectOne('/api/admin/sections/s1/versions/1').flush({ title: 'M', item: MEDICATIONS });
    api
      .expectOne('/api/admin/sections/s1/versions/99')
      .flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(preview().textContent).toContain('Any medication?');
    expect(element().textContent).not.toContain('did not load');
    await open('Medications Shared section, version 99');
    expect(editor().textContent).toContain('Version 99 does not exist.');
  });

  it('explains a condition on a question that is missing, later, or of another type', async () => {
    const when = (question: string, value: object) => [{ question, operator: '=', ...value }];
    const [smokes = smoking, many] = smoking.item ?? [];
    const odd = { linkId: 'odd', type: 'date', text: 'Odd' };
    await show([
      {
        ...smoking,
        item: [
          { ...smokes, enableWhen: when('gone', { answerBoolean: true }) },
          { ...many, enableWhen: when('last', { answerBoolean: true }) },
          { ...odd, enableWhen: when('smokes', { answerInteger: 1 }) },
          { linkId: 'last', type: 'boolean', text: 'Last' },
        ],
      },
    ]);
    await open('Do you smoke? Yes or no, conditional');
    expect(editor().textContent).toContain('This question does not exist.');
    await open('How many? Whole number, conditional');
    expect(editor().textContent).toContain('later in the form');
    await open('Do you smoke? Yes or no, conditional');
    await open('How many? Whole number, conditional');
    await open('Odd Date, conditional');
    expect(chosen('Answer')).toBe('Choose…');
  });

  it('keeps the focus on an option that moves', async () => {
    const answerOption = ['a', 'b', 'c'].map((code) => ({ valueCoding: { code, display: code } }));
    const question = { linkId: 'q', type: 'choice', text: 'Q', answerOption };
    await show([{ linkId: 's', type: 'group', text: 'S', item: [question] }]);
    await open('Q One choice');
    await click('Move up: option c');
    await click('Move up: option c');
    expect(document.activeElement).toBe(find('Move up: option c'));
    const codes = (await saved())[0]?.item?.[0]?.answerOption?.map((o) => o.valueCoding.code);
    expect(codes).toEqual(['c', 'a', 'b']);
  });

  it('does not say "saved" after another change', async () => {
    await show([smoking]);
    await fill('Title', 'New');
    await saved();
    expect(status()).toContain('The draft is saved.');
    await fill('Title', 'Newer');
    expect(status()).toBe('');
  });

  it('never gives a new question the ID of a removed one', async () => {
    await show([{ ...smoking, item: [] }], [smoking]);
    await add(lists()[0] ?? editor(), 'Yes or no', 'Smokes');
    expect((await saved())[0]?.item?.[0]?.linkId).toBe('smokes-2');
  });

  it('shows the changes since the active version', async () => {
    await show([smoking]);
    await click('Changes');
    expect(element().textContent).toContain('This draft is the same as version 1.');
    await click('Edit');
    await open('How many? Whole number');
    await fill('Text', 'How many each day?', editor());
    await click('Changes');
    const list = element().querySelector('.changes')?.textContent.replace(/\s+/g, ' ');
    expect(list).toContain('TextBefore: How many?Now: How many each day?');
  });

  it('sends a draft to the JSON view when the studio cannot show all of it', async () => {
    await show([{ ...smoking, prefix: '1' }]);
    expect(element().querySelector('app-item-list')).toBeNull();
    expect(element().textContent).toContain('cannot show: prefix.');
    await click('Open the JSON view');
    await fill('Questions, as JSON', JSON.stringify([smoking]));
    await click('Edit');
    expect(editor().textContent).toContain('Do you smoke?');
  });

  it('keeps the value when only the test changes, and drops it with the question', async () => {
    await show([smoking, { linkId: 'b', type: 'group', text: 'B' }]);
    await open('B Section');
    await click('Add a condition');
    await choose('Question', 'How many?');
    await fill('Answer', '5', editor());
    await choose('Test', 'is at least');
    const condition = async () => (await saved())[1]?.enableWhen;
    expect(await condition()).toEqual([{ question: 'many', operator: '>=', answerInteger: 5 }]);
    await choose('Test', 'has no answer');
    expect(await condition()).toEqual([
      { question: 'many', operator: 'exists', answerBoolean: false },
    ]);
    await choose('Test', 'is not');
    expect(await condition()).toEqual([{ question: 'many', operator: '!=' }]);
    await click('Add a condition');
    await choose(
      'Question',
      'Do you smoke?',
      editor().querySelector('[aria-label="Condition 2"]') ?? undefined,
    );
    expect((await saved())[1]?.enableBehavior).toBe('all');
    await click('Remove condition 1');
    expect((await saved())[1]).not.toHaveProperty('enableBehavior');
  });
});
