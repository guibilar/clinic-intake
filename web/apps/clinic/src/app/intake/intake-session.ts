import { HttpErrorResponse } from '@angular/common/http';
import { computed, DestroyRef, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { FormDefinition, ResponseItem } from '@clinic-intake/form-engine';
import { ApiProblem, toApiProblem } from '../core/api-problem';
import { ClientReports } from '../core/client-reports';
import { FormState } from '../renderer/form-state';
import { IntakeApi, Revised } from './intake-api';

const SAVE_DELAY = 2_000;
const RETRY_DELAYS = [2_000, 4_000, 8_000, 16_000, 30_000];

/** `failed` tries again by itself. `refused` does not, because the same answers get the same reply. */
export type SaveState = 'saved' | 'waiting' | 'saving' | 'failed' | 'refused';

/**
 * The response that this browser works on. It loads the response, saves changes, and submits. There is at most one save
 * at a time, because each one needs the revision of the one before.
 */
@Injectable()
export class IntakeSession {
  private readonly api = inject(IntakeApi);
  private readonly reports = inject(ClientReports);

  readonly status = signal<'loading' | 'failed' | 'none' | 'expired' | 'draft' | 'submitted'>(
    'loading',
  );
  readonly problem = signal<ApiProblem | null>(null);
  readonly form = signal<FormState | null>(null);
  readonly submittedAt = signal<string | null>(null);
  readonly saveState = signal<SaveState>('saved');
  /** From the first failure to the next success, so that the warning does not blink with each try. */
  readonly saveFailed = signal(false);
  /** True after another tab changed the answers and this page loaded them again. */
  readonly replaced = signal(false);
  readonly submitting = signal(false);
  readonly unsaved = computed(() => this.saveState() !== 'saved');

  private responseId = '';
  private revision = '';
  private savedText = '';
  /** The bodies of saves without a reply. Each one can be stored or not. */
  private readonly uncertain = new Set<string>();
  private definition: { readonly id: string; readonly value: FormDefinition } | null = null;
  private timer: ReturnType<typeof setTimeout> | undefined;
  private failures = 0;
  private running: Promise<void> | null = null;
  private closed = false;

  constructor() {
    effect(() => {
      const response = this.form()?.response();
      if (response && this.status() === 'draft') untracked(() => this.changed(response));
    });
    inject(DestroyRef).onDestroy(() => {
      this.closed = true;
      clearTimeout(this.timer);
    });
  }

  async load(): Promise<void> {
    this.status.set('loading');
    this.problem.set(null);
    try {
      const current = await this.api.current();
      if (current) await this.use(current);
      else this.status.set('none');
    } catch (error) {
      this.problem.set(toApiProblem(error));
      this.status.set('failed');
    }
  }

  /** Saves now. True when nothing is left to save. */
  async flush(): Promise<boolean> {
    clearTimeout(this.timer);
    // Again after each wait, because two callers can wait for the same save.
    while (this.running) await this.running;
    const response = this.form()?.response();
    if (this.status() === 'draft' && response && this.needsSave(response)) {
      this.running = this.save(response).finally(() => (this.running = null));
      await this.running;
      // The patient can type during a save. Another call saves that.
      if (this.saveState() === 'waiting') return this.flush();
    }
    return !this.unsaved();
  }

  /** Submits the saved answers. False when they are not submitted, and then the page shows why. */
  async submit(): Promise<boolean> {
    if (this.submitting()) return false;
    this.submitting.set(true);
    this.problem.set(null);
    this.replaced.set(false);
    try {
      if (!(await this.flush()) || this.status() !== 'draft' || this.replaced()) return false;
      await this.use(await this.api.submit(this.revision));
      return true;
    } catch (error) {
      if (!(await this.handleOutdatedPage(error))) this.problem.set(toApiProblem(error));
      return false;
    } finally {
      this.submitting.set(false);
    }
  }

  private needsSave(response: readonly ResponseItem[]): boolean {
    return this.uncertain.size > 0 || textOf(response) !== this.savedText;
  }

  private changed(response: readonly ResponseItem[]): void {
    if (!this.needsSave(response)) {
      clearTimeout(this.timer);
      if (this.running === null) {
        this.saveState.set('saved');
        this.saveFailed.set(false);
      }
      return;
    }
    this.replaced.set(false);
    // The save that runs, or the next try, takes this change too.
    if (this.running || this.saveState() === 'failed') return;
    this.saveState.set('waiting');
    this.schedule(SAVE_DELAY);
  }

  private schedule(delay: number): void {
    clearTimeout(this.timer);
    if (!this.closed) this.timer = setTimeout(() => void this.flush(), delay);
  }

  private async save(response: readonly ResponseItem[]): Promise<void> {
    const text = textOf(response);
    this.saveState.set('saving');
    try {
      this.revision = await this.api.save({ answers: response }, this.revision);
      this.confirmed(text);
    } catch (error) {
      if (await this.handleOutdatedPage(error)) return;
      // Only the first one: the next tries fail for the same reason.
      if (!this.saveFailed()) this.reports.saveFailed(toApiProblem(error).traceId);
      if (error instanceof HttpErrorResponse && isFinal(error.status)) {
        this.saveState.set('refused');
        this.saveFailed.set(true);
        return;
      }
      this.uncertain.add(text);
      this.saveState.set('failed');
      this.saveFailed.set(true);
      this.schedule(RETRY_DELAYS[Math.min(this.failures++, RETRY_DELAYS.length - 1)] ?? 0);
    }
  }

  private confirmed(text: string): void {
    this.savedText = text;
    this.saveFailed.set(false);
    this.uncertain.clear();
    this.failures = 0;
    const form = this.form();
    if (form && textOf(form.response()) !== text) {
      this.saveState.set('waiting');
      this.schedule(SAVE_DELAY);
    } else {
      this.saveState.set('saved');
    }
  }

  /** Handles the replies that mean that this page is not up to date. True when it did. */
  private async handleOutdatedPage(error: unknown): Promise<boolean> {
    if (!(error instanceof HttpErrorResponse)) return false;
    if (error.status === 401) {
      this.status.set('expired');
      return true;
    }
    if (error.status !== 409 && error.status !== 412) return false;

    try {
      const current = await this.api.current();
      const stored = current && textOf(current.response.answers);
      if (current === null || stored === null) {
        this.status.set('expired');
      } else if (
        current.response.id === this.responseId &&
        !current.response.submittedAt &&
        this.uncertain.has(stored)
      ) {
        // Our own save was stored, and only its reply was lost.
        this.revision = current.revision;
        this.confirmed(stored);
      } else {
        await this.use(current);
        this.replaced.set(!current.response.submittedAt);
      }
      return true;
    } catch {
      return false;
    }
  }

  private async use({ response, revision }: Revised): Promise<void> {
    if (this.definition?.id !== response.formVersionId) {
      this.definition = {
        id: response.formVersionId,
        value: await this.api.definition(response.formVersionId),
      };
    }
    const form = new FormState(this.definition.value, response.answers);
    this.responseId = response.id;
    this.revision = revision;
    this.savedText = textOf(form.response());
    this.uncertain.clear();
    this.failures = 0;
    this.saveState.set('saved');
    this.saveFailed.set(false);
    this.form.set(form);
    this.submittedAt.set(response.submittedAt ?? null);
    this.status.set(response.submittedAt ? 'submitted' : 'draft');
  }
}

/** The API understood the request and does not accept these answers. */
function isFinal(status: number): boolean {
  return [400, 413, 422].includes(status);
}

/** Equal answers give equal text, whatever the order of the properties. */
function textOf(answers: readonly ResponseItem[]): string {
  return JSON.stringify(answers, (_, value: unknown) =>
    typeof value === 'object' && value !== null && !Array.isArray(value)
      ? Object.fromEntries(Object.entries(value).sort(([a], [b]) => (a < b ? -1 : 1)))
      : value,
  );
}
