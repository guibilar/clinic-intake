import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ResponseItem } from '@clinic-intake/form-engine';
import { formOf } from '../../testing/form-of';
import { IntakeSession } from './intake-session';

const ANSWERS = '/api/responses/current/answers';
const CURRENT = '/api/responses/current';
const definition = formOf([
  {
    linkId: 'section',
    type: 'group',
    text: 'Section',
    item: [{ linkId: 'name', type: 'string', text: 'Name' }],
  },
]);

const named = (name: string): ResponseItem[] => [
  { linkId: 'section', item: [{ linkId: 'name', answer: [{ valueString: name }] }] },
];

describe('IntakeSession', () => {
  let session: IntakeSession;
  let api: HttpTestingController;

  /** Lets the promises of the session and the effects run. */
  const settle = async (milliseconds = 0) => {
    TestBed.tick();
    await vi.advanceTimersByTimeAsync(milliseconds);
    TestBed.tick();
  };
  const type = async (name: string) => {
    session.form()?.setAnswers('name', [{ valueString: name }]);
    await settle();
  };
  const reply = (revision: string, answers: readonly ResponseItem[], submittedAt?: string) => {
    api.expectOne(CURRENT).flush(
      {
        id: 'r1',
        formVersionId: 'v1',
        formTitle: 'Test',
        answers,
        submittedAt,
        expiresAt: '2030-01-01',
      },
      { headers: { ETag: revision } },
    );
  };

  beforeEach(async () => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [IntakeSession, provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(HttpTestingController);
    session = TestBed.inject(IntakeSession);
    void session.load();
    reply('"1"', []);
    await settle();
    api.expectOne('/api/form-versions/v1').flush(definition);
    await settle();
  });

  afterEach(() => {
    api.verify();
    vi.useRealTimers();
  });

  it('saves once, two seconds after the last change', async () => {
    await type('A');
    await settle(1_500);
    await type('Ana');
    await settle(1_999);
    api.expectNone(ANSWERS);
    await settle(1);

    const save = api.expectOne(ANSWERS);
    expect(save.request.headers.get('If-Match')).toBe('"1"');
    expect(save.request.body).toEqual({ answers: named('Ana') });
    expect(session.saveState()).toBe('saving');
    save.flush(null, { headers: { ETag: '"2"' } });
    await settle();
    expect(session.saveState()).toBe('saved');
  });

  it('does not save a change that the patient took back', async () => {
    await type('Ana');
    session.form()?.setAnswers('name', []);
    await settle(10_000);
    expect(session.saveState()).toBe('saved');
  });

  it('runs one save at a time, and the next one has the new revision', async () => {
    await type('A');
    await settle(2_000);
    const first = api.expectOne(ANSWERS);
    await type('Ana');
    await settle(10_000);
    api.expectNone(ANSWERS);
    first.flush(null, { headers: { ETag: '"2"' } });
    await settle(2_000);

    const second = api.expectOne(ANSWERS);
    expect(second.request.headers.get('If-Match')).toBe('"2"');
    expect(second.request.body).toEqual({ answers: named('Ana') });
    second.flush(null, { headers: { ETag: '"3"' } });
    await settle();
    expect(session.saveState()).toBe('saved');
  });

  it('tries a failed save again with more time between, and keeps the answers', async () => {
    await type('Ana');
    await settle(2_000);
    for (const delay of [2_000, 4_000, 8_000]) {
      api.expectOne(ANSWERS).error(new ProgressEvent('error'));
      await settle(delay - 1);
      expect(session.saveState()).toBe('failed');
      api.expectNone(ANSWERS);
      await settle(1);
    }
    const save = api.expectOne(ANSWERS);
    expect(save.request.body).toEqual({ answers: named('Ana') });
    save.flush(null, { headers: { ETag: '"2"' } });
    await settle();
    expect(session.saveState()).toBe('saved');
    // Nothing is left to save.
    void session.flush();
    await settle();
  });

  it('shows one warning from the first failure to the next success', async () => {
    await type('Ana');
    await settle(2_000);
    api.expectOne(ANSWERS).error(new ProgressEvent('error'));
    await settle(2_000);
    expect(session.saveState()).toBe('saving');
    expect(session.saveFailed()).toBe(true);
    api.expectOne(ANSWERS).flush(null, { headers: { ETag: '"2"' } });
    await settle();
    expect(session.saveFailed()).toBe(false);
  });

  it('gives up on a request without a reply', async () => {
    await type('Ana');
    await settle(2_000);
    const save = api.expectOne(ANSWERS);
    expect(save.request.timeout).toBeGreaterThan(5_000);
    save.flush(null, { headers: { ETag: '"2"' } });
  });

  it('keeps newer answers when only the replies to earlier saves were lost', async () => {
    await type('A');
    await settle(2_000);
    api.expectOne(ANSWERS).error(new ProgressEvent('error'));
    await type('An');
    await settle(2_000);
    api.expectOne(ANSWERS).error(new ProgressEvent('error'));
    await type('Ana');
    await settle(4_000);
    api.expectOne(ANSWERS).flush(null, { status: 412, statusText: 'Precondition Failed' });
    await settle();
    reply('"2"', named('A'));
    await settle(2_000);

    expect(session.replaced()).toBe(false);
    const save = api.expectOne(ANSWERS);
    expect(save.request.headers.get('If-Match')).toBe('"2"');
    expect(save.request.body).toEqual({ answers: named('Ana') });
    save.flush(null, { headers: { ETag: '"3"' } });
  });

  it('loads the saved answers and tells the patient after a change in another tab', async () => {
    await type('Ana');
    await settle(2_000);
    api.expectOne(ANSWERS).flush(null, { status: 412, statusText: 'Precondition Failed' });
    await settle();
    reply('"5"', named('Bea'));
    await settle();

    expect(session.replaced()).toBe(true);
    expect(session.saveState()).toBe('saved');
    expect(session.form()?.answersOf('name')).toEqual([{ valueString: 'Bea' }]);
  });

  it('does not submit answers from another window that the patient has not seen', async () => {
    await type('Ana');
    const submitted = session.submit();
    await settle();
    api.expectOne(ANSWERS).flush(null, { status: 412, statusText: 'Precondition Failed' });
    await settle();
    reply('"5"', named('Bea'));
    await settle();
    expect(await submitted).toBe(false);
    expect(session.replaced()).toBe(true);
  });

  it('submits what the patient typed during the save before it', async () => {
    await type('A');
    const submitted = session.submit();
    await settle();
    const first = api.expectOne(ANSWERS);
    await type('Ana');
    first.flush(null, { headers: { ETag: '"2"' } });
    await settle();
    const second = api.expectOne(ANSWERS);
    expect(second.request.body).toEqual({ answers: named('Ana') });
    second.flush(null, { headers: { ETag: '"3"' } });
    await settle();
    const submit = api.expectOne(`${CURRENT}/submit`);
    expect(submit.request.headers.get('If-Match')).toBe('"3"');
    submit.flush({ id: 'r1', formVersionId: 'v1', answers: named('Ana'), submittedAt: 'x' });
    expect(await submitted).toBe(true);
  });

  it('shows the submitted form after a submission in another tab', async () => {
    await type('Ana');
    await settle(2_000);
    api.expectOne(ANSWERS).flush(null, { status: 409, statusText: 'Conflict' });
    await settle();
    reply('"6"', named('Bea'), '2026-01-01T00:00:00Z');
    await settle();
    expect(session.status()).toBe('submitted');
  });

  it('says when the session is over', async () => {
    await type('Ana');
    await settle(2_000);
    api.expectOne(ANSWERS).flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle(60_000);
    expect(session.status()).toBe('expired');
  });

  it('does not repeat a save that the API refused, until the next change', async () => {
    await type('Ana');
    await settle(2_000);
    api.expectOne(ANSWERS).flush(null, { status: 422, statusText: 'Unprocessable Content' });
    await settle(60_000);
    expect(session.saveState()).toBe('refused');
    await type('Bea');
    await settle(2_000);
    api.expectOne(ANSWERS).flush(null, { headers: { ETag: '"2"' } });
  });

  it('saves before it submits, and repeats a submission without a reply', async () => {
    const submit = `${CURRENT}/submit`;
    await type('Ana');
    const first = session.submit();
    await settle();
    api.expectNone(submit);
    api.expectOne(ANSWERS).flush(null, { headers: { ETag: '"2"' } });
    await settle();
    api.expectOne(submit).error(new ProgressEvent('error'));
    expect(await first).toBe(false);
    expect(session.problem()?.unreachable).toBe(true);
    expect(session.status()).toBe('draft');

    const second = session.submit();
    await settle();
    api.expectOne(submit).flush(
      {
        formVersionId: 'v1',
        formTitle: 'Test',
        answers: named('Ana'),
        submittedAt: '2026-01-01',
      },
      { headers: { ETag: '"3"' } },
    );
    expect(await second).toBe(true);
    expect(session.status()).toBe('submitted');
  });
});
