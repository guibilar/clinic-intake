import { computed, signal } from '@angular/core';
import { Answer, FormDefinition, FormItem, ResponseItem } from '@clinic-intake/form-engine';
import {
  ALLOWED_IN_DRAFT,
  allItems,
  enabledItems,
  errorsOf,
  flatten,
  QuestionError,
  responseOf,
} from '@clinic-intake/form-view';

/**
 * The answers of one form, and everything that follows from them. It knows nothing about the API, so any page can use
 * it with the renderer.
 */
export class FormState {
  /** Every answer that the patient gave. Answers of disabled questions stay here, and `response` leaves them out. */
  private readonly answers = signal<ReadonlyMap<string, readonly Answer[]>>(new Map());
  /** Text that has no value, such as "ten" for a number, by question. */
  private readonly unreadable = signal<ReadonlyMap<string, string>>(new Map());
  private readonly shown = signal<ReadonlySet<string>>(new Set());

  constructor(
    readonly definition: FormDefinition,
    saved: readonly ResponseItem[],
  ) {
    this.answers.set(flatten(saved));
  }

  /** The same answers in another version of the form, for the preview of an editor. */
  withDefinition(definition: FormDefinition): FormState {
    const next = new FormState(definition, []);
    next.answers.set(this.answers());
    next.unreadable.set(this.unreadable());
    next.shown.set(this.shown());
    return next;
  }

  readonly enabled = computed(() => enabledItems(this.definition, this.answers()));

  /** All errors that stop a submission, in form order. */
  readonly errors = computed(() =>
    errorsOf(this.definition, this.answers(), this.enabled(), this.unreadable()),
  );

  /** What the API can save now. */
  readonly response = computed(() =>
    responseOf(this.definition, this.answers(), this.enabled(), this.errors()),
  );

  /** True when a field shows something that `response` leaves out because of its error. */
  readonly hasUnsent = computed(() =>
    [...this.errors()].some(
      ([linkId, error]) =>
        error === 'unreadable' ||
        (!ALLOWED_IN_DRAFT.has(error) && this.answersOf(linkId).length > 0),
    ),
  );

  /** Each section is one step. A step whose section is disabled does not exist for the patient. */
  readonly steps = computed(() =>
    this.definition.item
      .map((section, index) => ({ section, number: index + 1 }))
      .filter(({ section }) => this.enabled().has(section.linkId)),
  );

  answersOf(linkId: string): readonly Answer[] {
    return this.answers().get(linkId) ?? [];
  }

  setAnswers(linkId: string, answers: readonly Answer[]): void {
    this.answers.update((all) => new Map(all).set(linkId, answers));
    this.setUnreadable(linkId, null);
  }

  /** Keeps no answer, and reports the question until the text has a value or is empty. */
  setUnreadableText(linkId: string, text: string): void {
    this.setAnswers(linkId, []);
    this.setUnreadable(linkId, text);
  }

  unreadableText(linkId: string): string | null {
    return this.unreadable().get(linkId) ?? null;
  }

  /** The error to show now. A question that the patient has not visited yet shows none. */
  visibleError(linkId: string): QuestionError | null {
    return this.shown().has(linkId) ? (this.errors().get(linkId) ?? null) : null;
  }

  /** After the patient leaves a question. An empty one is not an error yet. */
  visited(linkId: string): void {
    if (this.errors().get(linkId) !== 'answer.required') this.show([linkId]);
  }

  /** Shows all errors in an item and returns the linkId of the first one. */
  showErrors(section: FormItem): string | null {
    const wrong = allItems([section])
      .map((item) => item.linkId)
      .filter((linkId) => this.errors().has(linkId));
    this.show(wrong);
    return wrong[0] ?? null;
  }

  private show(linkIds: readonly string[]): void {
    this.shown.update((shown) => new Set([...shown, ...linkIds]));
  }

  private setUnreadable(linkId: string, text: string | null): void {
    if (text === null && !this.unreadable().has(linkId)) return;
    this.unreadable.update((all) => {
      const next = new Map(all);
      if (text !== null) next.set(linkId, text);
      else next.delete(linkId);
      return next;
    });
  }
}
