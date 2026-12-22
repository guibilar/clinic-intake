import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { Answer, FormItem } from '@clinic-intake/form-engine';
import { errorText } from './error-text';
import { FormState } from './form-state';
import { optionsOf } from './options';

/** A question with a list of options: yes or no, one option, or several. */
@Component({
  selector: 'app-choice-question',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './question.css',
  template: `
    <!-- A group of check boxes has no property for "required", so its text says when an answer is optional. -->
    <fieldset
      tabindex="-1"
      [id]="id()"
      [attr.role]="item().repeats ? null : 'radiogroup'"
      [attr.aria-required]="item().repeats ? null : (item().required ?? null)"
      [attr.aria-invalid]="item().repeats ? null : !!error()"
      [attr.aria-describedby]="error() ? id() + '-error' : null"
    >
      <legend class="label">
        {{ item().text }}
        @if (!item().required) {
          <span class="optional">(optional)</span>
        }
        @if (item().repeats) {
          <span class="hint">Choose all that apply.</span>
        }
      </legend>
      @if (error(); as error) {
        <p class="error" [id]="id() + '-error'">{{ error }}</p>
      }
      @for (option of options(); track option.key) {
        <label class="option">
          <input
            [type]="item().repeats ? 'checkbox' : 'radio'"
            [name]="id()"
            [checked]="chosen().has(option.key)"
            (change)="choose(option.key)"
          />
          {{ option.label }}
        </label>
      }
      @if (!item().repeats && !item().required && chosen().size > 0) {
        <button type="button" class="clear" (click)="clear()">
          Clear<span class="visually-hidden"> the answer to {{ item().text }}</span>
        </button>
      }
    </fieldset>
  `,
})
export class ChoiceQuestion {
  readonly item = input.required<FormItem>();
  readonly state = input.required<FormState>();
  protected readonly id = computed(() => `question-${this.item().linkId}`);
  protected readonly options = computed(() => optionsOf(this.item()));
  protected readonly chosen = computed(() => {
    const answers = this.state().answersOf(this.item().linkId);
    return new Set(
      this.options()
        .filter((option) => answers.some((answer) => option.matches(answer)))
        .map((option) => option.key),
    );
  });
  protected readonly error = computed(() => {
    const error = this.state().visibleError(this.item().linkId);
    return error && errorText(error, this.item());
  });

  protected choose(key: string): void {
    const chosen = new Set(this.item().repeats ? this.chosen() : []);
    if (chosen.has(key)) chosen.delete(key);
    else chosen.add(key);
    // In the order of the form, so that the order of the clicks does not make another answer.
    const answers: Answer[] = this.options()
      .filter((option) => chosen.has(option.key))
      .map((option) => option.answer);
    this.state().setAnswers(this.item().linkId, answers);
  }

  protected clear(): void {
    this.state().setAnswers(this.item().linkId, []);
    document.getElementById(this.id())?.focus();
  }
}
