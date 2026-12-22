import { HttpErrorResponse } from '@angular/common/http';
import { createEnvironmentInjector, EnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ResponseItem } from '@clinic-intake/form-engine';
import { formOf } from '../../testing/form-of';
import { IntakeApi, Revised } from './intake-api';
import { IntakeSession } from './intake-session';

const definition = formOf([
  {
    linkId: 'section',
    type: 'group',
    text: 'Section',
    item: [{ linkId: 'name', type: 'string', text: 'Name' }],
  },
]);

/** The rules of the real API for one browser, behind a network that loses requests and replies. */
class UnreliableApi {
  id = 1;
  answers: readonly ResponseItem[] = [];
  revision = 1;
  submittedAt: string | undefined;
  lossRate = 0;

  constructor(private readonly random: () => number) {}

  current = () => this.send(() => this.revised());
  definition = () => Promise.resolve(definition);
  /** Another tab starts a new form. */
  restart = () => {
    this.id++;
    this.answers = [];
    this.revision = 1;
  };
  save = (body: { answers: readonly ResponseItem[] }, revision: string) =>
    this.send(() => {
      if (this.submittedAt) throw new HttpErrorResponse({ status: 409 });
      this.check(revision);
      this.answers = body.answers;
      this.revision++;
      return this.tag();
    });
  submit = (revision: string) =>
    this.send(() => {
      if (!this.submittedAt) {
        this.check(revision);
        this.submittedAt = '2026-01-01T00:00:00Z';
        this.revision++;
      }
      return this.revised();
    });

  private tag(): string {
    return `${String(this.id)}-${String(this.revision)}`;
  }

  private check(revision: string): void {
    if (revision !== this.tag()) throw new HttpErrorResponse({ status: 412 });
  }

  private revised(): Revised {
    const { answers, submittedAt } = this;
    const response = {
      id: String(this.id),
      formVersionId: 'v',
      formTitle: 'Test',
      answers,
      expiresAt: '',
    };
    return {
      response: submittedAt ? { ...response, submittedAt } : response,
      revision: this.tag(),
    };
  }

  private async send<T>(handle: () => T): Promise<T> {
    const wait = () => new Promise((done) => setTimeout(done, this.random() * 3_000));
    const lost = () => {
      if (this.random() < this.lossRate) throw new HttpErrorResponse({ status: 0 });
    };
    await wait();
    lost();
    const reply = handle();
    await wait();
    lost();
    return reply;
  }
}

function randomFrom(seed: number): () => number {
  let state = seed;
  return () => {
    state = (state * 1_664_525 + 1_013_904_223) % 4_294_967_296;
    return state / 4_294_967_296;
  };
}

describe('IntakeSession on an unreliable network', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it.each(Array.from({ length: 150 }, (_, seed) => seed + 1))(
    'never loses what one patient typed (seed %i)',
    async (seed) => {
      const random = randomFrom(seed);
      const api = new UnreliableApi(random);
      TestBed.configureTestingModule({
        providers: [IntakeSession, { provide: IntakeApi, useValue: api }],
      });
      const session = TestBed.inject(IntakeSession);
      const settle = async (milliseconds: number) => {
        TestBed.tick();
        await vi.advanceTimersByTimeAsync(milliseconds);
        TestBed.tick();
      };
      void session.load();
      await settle(10_000);

      api.lossRate = 0.3;
      let typed = '';
      for (let step = 0; step < 25; step++) {
        const action = random();
        if (action < 0.6) {
          typed = `text ${String(Math.floor(random() * 4))}`;
          session.form()?.setAnswers('name', [{ valueString: typed }]);
        } else if (action < 0.75) {
          // For example, the page is hidden and the connection returns at the same time.
          void session.flush();
          void session.flush();
        }
        await settle(random() * 4_000);
        expect(session.replaced()).toBe(false);
      }

      api.lossRate = 0;
      await settle(120_000);
      expect(session.saveState()).toBe('saved');
      expect(session.form()?.answersOf('name')).toEqual(typed ? [{ valueString: typed }] : []);
      expect(JSON.stringify(api.answers)).toContain(typed);

      session.form()?.setAnswers('name', [{ valueString: 'last' }]);
      const submitted = session.submit();
      await settle(30_000);
      expect(await submitted).toBe(true);
      expect(JSON.stringify(api.answers)).toContain('last');
    },
  );

  it.each(Array.from({ length: 150 }, (_, seed) => seed + 1))(
    'never mixes the answers of two forms in two tabs (seed %i)',
    async (seed) => {
      const random = randomFrom(seed * 7_919);
      const api = new UnreliableApi(random);
      const root = TestBed.inject(EnvironmentInjector);
      const tabs = [0, 1].map(() =>
        createEnvironmentInjector([IntakeSession, { provide: IntakeApi, useValue: api }], root),
      );
      const sessions = tabs.map((tab) => tab.get(IntakeSession));
      const settle = async (milliseconds: number) => {
        TestBed.tick();
        await vi.advanceTimersByTimeAsync(milliseconds);
        TestBed.tick();
      };
      /** The response that each tab shows. A tab that loads another one shows new answers or says so. */
      const shown = [1, 1];
      const update = () => {
        sessions.forEach((session, tab) => {
          if (session.replaced()) shown[tab] = api.id;
        });
      };
      for (const session of sessions) void session.load();
      await settle(10_000);

      api.lossRate = 0.25;
      for (let step = 0; step < 20; step++) {
        const action = random();
        const tab = random() < 0.5 ? 0 : 1;
        if (action < 0.05) {
          api.restart();
        } else if (action < 0.7) {
          const text = `form ${String(shown[tab])}, ${String(Math.floor(random() * 3))}`;
          sessions[tab]?.form()?.setAnswers('name', random() < 0.2 ? [] : [{ valueString: text }]);
        }
        await settle(random() * 4_000);
        update();
        const stored = /form (\d+)/.exec(JSON.stringify(api.answers))?.[1];
        if (stored) expect(stored).toBe(String(api.id));
      }

      api.lossRate = 0;
      await settle(120_000);
      expect(sessions.map((session) => session.saveState())).toEqual(['saved', 'saved']);
      tabs.forEach((tab) => {
        tab.destroy();
      });
    },
  );
});
