import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { allItems, FormState, isQuestion, isSupported } from '../renderer/form-state';
import { errorText } from '../renderer/error-text';
import { answerText } from '../renderer/options';

/** All questions that apply to the patient, with their answers. */
@Component({
  selector: 'app-answer-list',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @for (section of sections(); track section.number) {
      <section>
        <div class="title">
          <h2>{{ section.title }}</h2>
          @if (editable()) {
            <a [routerLink]="['/intake', section.number]">
              Change<span class="visually-hidden"> {{ section.title }}</span>
            </a>
          }
        </div>
        <dl>
          @for (question of section.questions; track question.linkId) {
            <div>
              <dt>{{ question.text }}</dt>
              <dd [class.empty]="!question.answer">{{ question.answer || 'No answer' }}</dd>
              @if (editable() && question.error) {
                <dd class="error">{{ question.error }}</dd>
              }
            </div>
          }
        </dl>
      </section>
    }
  `,
  styles: `
    section {
      margin: 1.5rem 0;
      padding: 1rem;
      border: 1px solid var(--line);
      border-radius: 0.5rem;
      background: var(--surface);
    }
    .title {
      display: flex;
      align-items: baseline;
      justify-content: space-between;
      gap: 1rem;
    }
    h2 {
      margin: 0;
      font-size: 1.125rem;
    }
    dl {
      margin: 0;
    }
    dl div {
      margin-top: 1rem;
    }
    dt,
    .empty {
      color: var(--muted);
    }
    dd {
      margin: 0;
      overflow-wrap: anywhere;
      white-space: pre-wrap;
    }
    .error {
      color: var(--danger);
      font-weight: 600;
    }
  `,
})
export class AnswerList {
  readonly state = input.required<FormState>();
  readonly editable = input.required<boolean>();
  /** For a clinician: the text after an answer that has no code. */
  readonly uncoded = input('');

  protected readonly sections = computed(() => {
    const state = this.state();
    return state.steps().map(({ section, number }) => ({
      number,
      title: section.text,
      questions: allItems([section])
        .filter((item) => state.enabled().has(item.linkId))
        .filter((item) => isQuestion(item) || !isSupported(item))
        .map((item) => {
          const error = state.errors().get(item.linkId);
          return {
            linkId: item.linkId,
            text: item.text,
            answer: answerText(item, state.answersOf(item.linkId), this.uncoded()),
            error: error ? errorText(error, item) : null,
          };
        }),
    }));
  });
}
