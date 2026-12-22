import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  OnInit,
  untracked,
} from '@angular/core';
import { Answer, FormItem } from '@clinic-intake/form-engine';
import { errorText } from './error-text';
import { FormState } from './form-state';
import { MousePress } from './mouse-press';

/** A question that the patient answers in a text field: text, numbers, and dates. */
@Component({
  selector: 'app-text-question',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './question.css',
  template: `
    <label class="label" [for]="id()">
      {{ item().text }}
      @if (!item().required) {
        <span class="optional">(optional)</span>
      }
    </label>
    @if (error(); as error) {
      <p class="error" [id]="id() + '-error'">{{ error }}</p>
    }
    @if (item().type === 'text') {
      <textarea
        #field
        rows="4"
        [id]="id()"
        [value]="text()"
        [attr.aria-required]="item().required ?? null"
        [attr.aria-invalid]="!!error()"
        [attr.aria-describedby]="error() ? id() + '-error' : null"
        (input)="read(field)"
        (blur)="leave(field)"
      ></textarea>
    } @else {
      <input
        #field
        autocomplete="off"
        [class.number]="isNumber()"
        [class.date]="item().type === 'date'"
        [type]="item().type === 'date' ? 'date' : 'text'"
        [attr.inputmode]="
          item().type === 'integer' ? 'numeric' : item().type === 'decimal' ? 'decimal' : null
        "
        [id]="id()"
        [value]="text()"
        [attr.aria-required]="item().required ?? null"
        [attr.aria-invalid]="!!error()"
        [attr.aria-describedby]="error() ? id() + '-error' : null"
        (input)="read(field)"
        (blur)="leave(field)"
        (keydown.enter)="leave(field)"
      />
    }
  `,
})
export class TextQuestion implements OnInit {
  readonly item = input.required<FormItem>();
  readonly state = input.required<FormState>();
  private readonly mouse = inject(MousePress);
  protected readonly id = computed(() => `question-${this.item().linkId}`);
  protected readonly isNumber = computed(() => ['integer', 'decimal'].includes(this.item().type));
  protected readonly error = computed(() => {
    const error = this.state().visibleError(this.item().linkId);
    return error && errorText(error, this.item());
  });
  /** What the patient typed. It starts from the answer, and it stays as typed: "4,50" does not become "4.5". */
  protected readonly text = linkedSignal({
    source: () => ({ item: this.item(), state: this.state() }),
    computation: ({ item, state }) =>
      untracked(() => state.unreadableText(item.linkId) ?? textOf(state.answersOf(item.linkId)[0])),
  });

  ngOnInit(): void {
    // A browser does not give the text of an incomplete date, so the field is empty after a return to this step.
    const { linkId } = this.item();
    if (this.state().unreadableText(linkId) === '') this.state().setAnswers(linkId, []);
  }

  protected leave(field: HTMLInputElement | HTMLTextAreaElement): void {
    // Browsers send no input event for a part of a date, so this is the first chance to see it.
    if (this.item().type === 'date') this.read(field);
    const state = this.state();
    const { linkId } = this.item();
    this.mouse.afterClick(() => {
      state.visited(linkId);
    });
  }

  protected read(field: HTMLInputElement | HTMLTextAreaElement): void {
    const { linkId, type } = this.item();
    this.text.set(field.value);
    const answer = toAnswer(type, field.value);
    if (answer) this.state().setAnswers(linkId, [answer]);
    // A date field with only a day has the value "", and only this property tells.
    else if (field.value.trim() !== '' || field.validity.badInput)
      this.state().setUnreadableText(linkId, field.value);
    else this.state().setAnswers(linkId, []);
  }
}

function textOf(answer: Answer | undefined): string {
  const value =
    answer?.valueString ?? answer?.valueDate ?? answer?.valueInteger ?? answer?.valueDecimal ?? '';
  return String(value);
}

function toAnswer(type: string, text: string): Answer | null {
  const trimmed = text.trim();
  if (trimmed === '') return null;
  switch (type) {
    case 'integer':
      return /^-?\d{1,15}$/.test(trimmed) ? { valueInteger: Number(trimmed) } : null;
    case 'decimal':
      return /^-?\d{1,15}([.,]\d{1,15})?$/.test(trimmed)
        ? { valueDecimal: Number(trimmed.replace(',', '.')) }
        : null;
    case 'date':
      return { valueDate: trimmed };
    default:
      // The API refuses this character, which only a paste can contain.
      return { valueString: text.replaceAll('\0', '') };
  }
}
