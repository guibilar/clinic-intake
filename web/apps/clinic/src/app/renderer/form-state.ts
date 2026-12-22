import { computed, signal } from '@angular/core';
import {
  Answer,
  AnswerErrorCode,
  evaluate,
  Extension,
  FormDefinition,
  FormItem,
  ResponseItem,
} from '@clinic-intake/form-engine';

/** What can be wrong with a question: the rules of the engine, and two problems that only a page can have. */
export type QuestionError = AnswerErrorCode | 'unreadable' | 'unsupported';

/** The API accepts these in a draft. An answer with another error stays in the page until the patient corrects it. */
const ALLOWED_IN_DRAFT: ReadonlySet<QuestionError> = new Set<QuestionError>([
  'answer.above_maximum',
  'answer.below_minimum',
  'answer.in_future',
  'answer.too_long',
  'answer.too_many_decimals',
]);

const QUESTION_TYPES: ReadonlySet<string> = new Set([
  'boolean',
  'integer',
  'decimal',
  'date',
  'string',
  'text',
  'choice',
  'open-choice',
]);

export function isQuestion(item: FormItem): boolean {
  return QUESTION_TYPES.has(item.type);
}

/** A newer API can send a type that this client does not know. */
export function isSupported(item: FormItem): boolean {
  return isQuestion(item) || item.type === 'group' || item.type === 'display';
}

export function limitOf(item: FormItem, name: 'minValue' | 'maxValue'): string | null {
  const url = `http://hl7.org/fhir/StructureDefinition/${name}`;
  const limit: Extension | undefined = item.extension?.find((extension) => extension.url === url);
  const value = limit?.valueInteger ?? limit?.valueDecimal ?? limit?.valueDate;
  return value === undefined ? null : String(value);
}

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

  /** The enabled items. An unknown answer cannot enable an item, so all answers can take part. */
  readonly enabled = computed<ReadonlySet<string>>(() => {
    // Disabled questions have no answer for the engine, so one pass over all answers is enough.
    const all = nest(this.definition.item, this.answers(), () => true);
    return new Set(evaluate(this.definition, all, 'draft', localToday()).enabled);
  });

  /** All errors that stop a submission, in form order. */
  readonly errors = computed<ReadonlyMap<string, QuestionError>>(() => {
    const enabled = this.enabled();
    const given = nest(this.definition.item, this.answers(), (id) => enabled.has(id));
    const byRule = new Map(
      evaluate(this.definition, given, 'submit', localToday()).errors.map((error) => [
        error.linkId,
        error.code,
      ]),
    );
    const errors = new Map<string, QuestionError>();
    for (const item of allItems(this.definition.item)) {
      if (!enabled.has(item.linkId)) continue;
      const error = this.unreadable().has(item.linkId)
        ? 'unreadable'
        : item.required && !isSupported(item)
          ? 'unsupported'
          : byRule.get(item.linkId);
      if (error) errors.set(item.linkId, error);
    }
    return errors;
  });

  /** What the API can save now. */
  readonly response = computed<readonly ResponseItem[]>(() => {
    const enabled = this.enabled();
    const errors = this.errors();
    return nest(this.definition.item, this.answers(), (id) => {
      const error = errors.get(id);
      return enabled.has(id) && (error === undefined || ALLOWED_IN_DRAFT.has(error));
    });
  });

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

/** The date where the patient is, which can differ from the date in UTC. */
function localToday(): string {
  const now = new Date();
  const digits = (value: number, length: number) => String(value).padStart(length, '0');
  return `${digits(now.getFullYear(), 4)}-${digits(now.getMonth() + 1, 2)}-${digits(now.getDate(), 2)}`;
}

export function allItems(items: readonly FormItem[]): FormItem[] {
  return items.flatMap((item) => [item, ...allItems(item.item ?? [])]);
}

function flatten(items: readonly ResponseItem[]): Map<string, readonly Answer[]> {
  const answers = new Map<string, readonly Answer[]>();
  const visit = (item: ResponseItem): void => {
    if (item.answer) answers.set(item.linkId, item.answer);
    item.item?.forEach(visit);
  };
  items.forEach(visit);
  return answers;
}

/** Puts answers into the structure of the form. Empty groups and questions are left out. */
function nest(
  items: readonly FormItem[],
  answers: ReadonlyMap<string, readonly Answer[]>,
  include: (linkId: string) => boolean,
): ResponseItem[] {
  return items.flatMap((item): ResponseItem[] => {
    const { linkId } = item;
    if (item.type === 'group') {
      const children = nest(item.item ?? [], answers, include);
      return children.length > 0 ? [{ linkId, item: children }] : [];
    }
    const answer = answers.get(linkId) ?? [];
    return isQuestion(item) && answer.length > 0 && include(linkId) ? [{ linkId, answer }] : [];
  });
}
