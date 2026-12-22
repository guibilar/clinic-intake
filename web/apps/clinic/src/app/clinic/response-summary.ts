import { DatePipe, DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  linkedSignal,
  resource,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { Review } from '@clinic-intake/api-client';
import { allItems, answerText } from '@clinic-intake/form-view';
import { ApiProblem, problemOf, toApiProblem } from '../core/api-problem';
import { PageTitle } from '../core/page-title';
import { ProblemMessage } from '../core/problem-message';
import { AnswerList } from '../intake/answer-list';
import { IntakeApi } from '../intake/intake-api';
import { FocusOnShow } from '../staff/focus-on-show';
import { referenceOf } from '../staff/reference';
import { StaffSession } from '../staff/staff-session';
import { ClinicApi } from './clinic-api';
import { FormState } from '../renderer/form-state';

const IMPORTANT = 'important';
const UNCODED = ' (as typed, no code)';

/** One submitted form: first the answers with a flag, then all answers, with the questions that the patient saw. */
@Component({
  selector: 'app-response-summary',
  imports: [AnswerList, DatePipe, FocusOnShow, ProblemMessage, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p><a routerLink="/clinic" queryParamsHandling="preserve">All submitted forms</a></p>
    @if (loaded.hasValue()) {
      @let response = loaded.value().response;
      <h1 appFocusOnShow>{{ response.formTitle }}</h1>
      <p>
        Submitted {{ response.submittedAt | date: 'd MMMM y, HH:mm' }}<br />
        <span class="muted">
          Version {{ response.formVersion }} of the form, reference {{ reference() }}
        </span>
      </p>
      <p #reviewed role="status" tabindex="-1">
        @if (review(); as review) {
          Reviewed by {{ review.reviewedBy }}, {{ review.reviewedAt | date: 'd MMMM y, HH:mm' }}
        }
      </p>
      <div class="actions">
        @if (!review()) {
          <button type="button" [attr.aria-disabled]="busy()" (click)="markAsReviewed()">
            Mark as reviewed
          </button>
        }
        <button type="button" class="secondary" [attr.aria-disabled]="busy()" (click)="download()">
          Download as FHIR
        </button>
      </div>
      @if (problem(); as problem) {
        <app-problem-message [problem]="problem" />
      }
      <h2>Answers with a flag</h2>
      @for (question of flagged(); track question.linkId) {
        <div class="flagged" [class.important]="question.isImportant">
          <p class="muted">{{ question.text }}</p>
          <p class="answer">{{ question.answer || 'No answer' }}</p>
          @for (flag of question.flags; track $index) {
            <p class="message-line">
              <span class="flag" [class.important]="flag.severity === important">
                {{ flag.severity === important ? 'Important' : 'Information' }}
              </span>
              {{ flag.message }}
            </p>
          }
        </div>
      } @empty {
        <p>No answer has a flag.</p>
      }
      <app-answer-list [state]="loaded.value().state" [editable]="false" [uncoded]="uncoded" />
    } @else if (missing()) {
      <h1 appFocusOnShow>This page does not exist</h1>
      <p>There is no submitted form at this address.</p>
    } @else if (problem()) {
      <h1 appFocusOnShow>The answers did not load</h1>
      <app-problem-message [problem]="problem()!" />
      <button type="button" (click)="loaded.reload()">Try again</button>
    } @else {
      <p role="status">Loading…</p>
    }
  `,
  styleUrls: ['../staff/staff.css', './clinic.css'],
})
export class ResponseSummary {
  private readonly api = inject(ClinicApi);
  private readonly intake = inject(IntakeApi);
  private readonly session = inject(StaffSession);
  private readonly title = inject(PageTitle);
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);
  private readonly reviewed = viewChild<ElementRef<HTMLElement>>('reviewed');

  readonly id = input.required<string>();
  protected readonly important = IMPORTANT;
  protected readonly uncoded = UNCODED;
  protected readonly reference = computed(() => referenceOf(this.id()));
  protected readonly problem = signal<ApiProblem | null>(null);
  protected readonly missing = signal(false);
  protected readonly busy = signal(false);

  protected readonly loaded = resource({
    params: () => (this.session.isClinician() ? this.id() : undefined),
    loader: async ({ params: id }) => {
      this.problem.set(null);
      this.missing.set(false);
      try {
        const response = await this.api.read(id).catch((error: unknown) => {
          this.missing.set(problemOf(error).status === 404);
          throw error;
        });
        const definition = await this.intake.definition(response.formVersionId);
        this.title.setPage(response.formTitle);
        return { response, state: new FormState(definition, response.answers) };
      } catch (error) {
        if (!this.missing()) this.fail(error);
        throw error;
      }
    },
  });

  protected readonly review = linkedSignal<Review | null>(() => {
    if (!this.loaded.hasValue()) return null;
    const { reviewedAt, reviewedBy } = this.loaded.value().response;
    return reviewedAt && reviewedBy ? { reviewedAt, reviewedBy } : null;
  });

  /** Each question once, the important ones first, and otherwise in the order of the form. */
  protected readonly flagged = computed(() => {
    if (!this.loaded.hasValue()) return [];
    const { response, state } = this.loaded.value();
    const questions = allItems(state.definition.item).flatMap((item) => {
      const flags = response.flags.filter((flag) => flag.linkId === item.linkId);
      if (flags.length === 0) return [];
      return {
        linkId: item.linkId,
        text: item.text,
        answer: answerText(item, state.answersOf(item.linkId), UNCODED),
        isImportant: flags.some((flag) => flag.severity === IMPORTANT),
        flags: [...flags].sort(
          (a, b) => Number(b.severity === IMPORTANT) - Number(a.severity === IMPORTANT),
        ),
      };
    });
    return questions.sort((a, b) => Number(b.isImportant) - Number(a.isImportant));
  });

  protected markAsReviewed(): Promise<void> {
    return this.run(async () => {
      this.review.set(await this.api.review(this.id()));
      // The button disappears, and the focus must not disappear with it.
      afterNextRender(() => this.reviewed()?.nativeElement.focus(), { injector: this.injector });
    });
  }

  protected download(): Promise<void> {
    return this.run(async () => {
      const resource = await this.api.export(this.id());
      const url = URL.createObjectURL(new Blob([resource], { type: 'application/fhir+json' }));
      const link = this.document.createElement('a');
      link.href = url;
      link.download = `response-${this.reference()}.json`;
      link.click();
      // Some browsers start the download only after this turn.
      setTimeout(() => {
        URL.revokeObjectURL(url);
      }, 10_000);
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.problem.set(null);
    try {
      await action();
    } catch (error) {
      this.fail(error);
    } finally {
      this.busy.set(false);
    }
  }

  private fail(error: unknown): void {
    if (!this.session.hasEnded(error)) this.problem.set(toApiProblem(error));
  }
}
