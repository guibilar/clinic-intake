import { DatePipe } from '@angular/common';
import {
  afterNextRender,
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  Injector,
  input,
  linkedSignal,
  untracked,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { PageTitle } from '../core/page-title';
import { ProblemMessage } from '../core/problem-message';
import { FormItemView } from '../renderer/form-item';
import { AnswerList } from './answer-list';
import { IntakeSession, SaveState } from './intake-session';

const REVIEW = 'review';

const SAVE_TEXT: Record<SaveState, string> = {
  saved: 'Saved',
  waiting: 'Saving…',
  saving: 'Saving…',
  failed: 'Not saved. We will try again.',
  refused: 'Not saved',
};

/** The patient's form: one step for each section, then a review, then the confirmation. */
@Component({
  selector: 'app-intake',
  imports: [AnswerList, DatePipe, FormItemView, ProblemMessage, RouterLink],
  providers: [IntakeSession],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:beforeunload)': 'warnBeforeUnload($event)',
    '(window:online)': 'session.flush()',
    '(document:visibilitychange)': 'session.flush()',
  },
  templateUrl: './intake.html',
  styleUrl: './intake.css',
})
export class Intake {
  protected readonly session = inject(IntakeSession);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly title = inject(PageTitle);

  /** From the address: the number of a section in the form, or "review". */
  readonly step = input.required<string>();

  protected readonly steps = computed(() => this.session.form()?.steps() ?? []);
  protected readonly isReview = computed(() => this.step() === REVIEW);
  protected readonly position = computed(() =>
    this.isReview()
      ? this.steps().length
      : this.steps().findIndex(({ number }) => String(number) === this.step()),
  );
  protected readonly current = computed(() => this.steps()[this.position()] ?? null);
  protected readonly previous = computed(() => this.steps()[this.position() - 1] ?? null);
  protected readonly next = computed(() => this.steps()[this.position() + 1] ?? null);
  protected readonly errorCount = computed(() => this.session.form()?.errors().size ?? 0);
  protected readonly saveText = computed(() => {
    const state = this.session.saveState();
    if (state === 'saved' && this.session.form()?.hasUnsent())
      return 'Not saved: answers with an error';
    return SAVE_TEXT[this.session.saveFailed() && state !== 'refused' ? 'failed' : state];
  });
  /**
   * The save state for a screen reader. It leaves out the short states in between, so that a patient hears "Saved" once
   * and not two messages after each answer.
   */
  protected readonly announcedSave = linkedSignal<string, string>({
    source: this.saveText,
    computation: (text, previous) =>
      text === SAVE_TEXT.saved || text.startsWith('Not saved') ? text : (previous?.value ?? ''),
  });
  /** The page that is visible. When it changes, the focus and the title follow. */
  private readonly view = computed(
    () => ({
      status: this.session.status(),
      step: this.step(),
      definition: this.session.form()?.definition,
    }),
    {
      equal: (a, b) =>
        a.status === b.status &&
        (a.status !== 'draft' || (a.step === b.step && a.definition === b.definition)),
    },
  );

  constructor() {
    void this.session.load();
    // An old link, or a step that no longer applies.
    effect(() => {
      if (this.session.status() === 'draft' && this.position() < 0) {
        untracked(() => void this.router.navigateByUrl('/intake/1', { replaceUrl: true }));
      }
    });
    afterRenderEffect(() => {
      if (this.view().status === 'loading') return;
      const heading = document.querySelector<HTMLElement>('h1');
      heading?.focus();
      this.title.setPage(heading?.textContent.trim() ?? '');
    });
    // A problem belongs to the page on which it happened.
    effect(() => {
      this.step();
      this.session.problem.set(null);
    });
  }

  /** Called by the router before each step too. The answers stay in the page then, so nothing has to wait. */
  async canLeave(nextUrl: string): Promise<boolean> {
    const saved = this.session.flush();
    return (
      nextUrl.startsWith('/intake/') ||
      this.session.status() !== 'draft' ||
      (await saved) ||
      confirm('Some answers are not saved. Do you want to leave this page?')
    );
  }

  protected warnBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.session.status() === 'draft' && this.session.unsaved()) {
      void this.session.flush();
      event.preventDefault();
    }
  }

  protected ignoreSecondClick(event: MouseEvent): void {
    if (event.detail > 1) event.preventDefault();
  }

  protected continue(): void {
    const section = this.current()?.section;
    const wrong = section && this.session.form()?.showErrors(section);
    if (wrong) {
      afterNextRender(() => document.getElementById(`question-${wrong}`)?.focus(), {
        injector: this.injector,
      });
      return;
    }
    void this.router.navigate(['/intake', this.next()?.number ?? REVIEW]);
  }

  protected async submit(): Promise<void> {
    if (this.errorCount() > 0) document.querySelector<HTMLElement>('#problems')?.focus();
    else await this.session.submit();
  }
}
