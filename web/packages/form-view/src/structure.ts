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
export const ALLOWED_IN_DRAFT: ReadonlySet<QuestionError> = new Set<QuestionError>([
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

/** The value of the attribute "autocomplete". Without one, a browser must not offer earlier answers of somebody else. */
export function autofillOf(item: FormItem): 'bday' | 'off' {
  const url = 'https://example.org/clinic-intake/fhir/autofill';
  const isBirthDate = item.extension?.some((e) => e.url === url && e.valueCode === 'bday');
  return isBirthDate ? 'bday' : 'off';
}

/** The answers of a form by question. Answers of disabled questions stay in it. */
export type Answers = ReadonlyMap<string, readonly Answer[]>;

/** The enabled items. An unknown answer cannot enable an item, so all answers can take part. */
export function enabledItems(definition: FormDefinition, answers: Answers): ReadonlySet<string> {
  // Disabled questions have no answer for the engine, so one pass over all answers is enough.
  const all = nest(definition.item, answers, () => true);
  return new Set(evaluate(definition, all, 'draft', localToday()).enabled);
}

/**
 * All errors that stop a submission, in form order.
 *
 * @param unreadable Questions whose field has a text without a value, such as "ten" for a number.
 */
export function errorsOf(
  definition: FormDefinition,
  answers: Answers,
  enabled: ReadonlySet<string>,
  unreadable: { has(linkId: string): boolean },
): ReadonlyMap<string, QuestionError> {
  const given = nest(definition.item, answers, (id) => enabled.has(id));
  const byRule = new Map(
    evaluate(definition, given, 'submit', localToday()).errors.map((error) => [
      error.linkId,
      error.code,
    ]),
  );
  const errors = new Map<string, QuestionError>();
  for (const item of allItems(definition.item)) {
    if (!enabled.has(item.linkId)) continue;
    const error = unreadable.has(item.linkId)
      ? 'unreadable'
      : item.required && !isSupported(item)
        ? 'unsupported'
        : byRule.get(item.linkId);
    if (error) errors.set(item.linkId, error);
  }
  return errors;
}

/** What the API can save now. */
export function responseOf(
  definition: FormDefinition,
  answers: Answers,
  enabled: ReadonlySet<string>,
  errors: ReadonlyMap<string, QuestionError>,
): readonly ResponseItem[] {
  return nest(definition.item, answers, (id) => {
    const error = errors.get(id);
    return enabled.has(id) && (error === undefined || ALLOWED_IN_DRAFT.has(error));
  });
}

/** The date where the patient is, which can differ from the date in UTC. */
export function localToday(): string {
  const now = new Date();
  const digits = (value: number, length: number) => String(value).padStart(length, '0');
  return `${digits(now.getFullYear(), 4)}-${digits(now.getMonth() + 1, 2)}-${digits(now.getDate(), 2)}`;
}

export function allItems(items: readonly FormItem[]): FormItem[] {
  return items.flatMap((item) => [item, ...allItems(item.item ?? [])]);
}

export function flatten(items: readonly ResponseItem[]): Map<string, readonly Answer[]> {
  const answers = new Map<string, readonly Answer[]>();
  const visit = (item: ResponseItem): void => {
    if (item.answer) answers.set(item.linkId, item.answer);
    item.item?.forEach(visit);
  };
  items.forEach(visit);
  return answers;
}

/** Puts answers into the structure of the form. Empty groups and questions are left out. */
export function nest(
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

/** Equal answers give an equal text, whatever the order of the properties. */
export function answersKey(answers: readonly ResponseItem[]): string {
  return JSON.stringify(answers, (_, value: unknown) =>
    typeof value === 'object' && value !== null && !Array.isArray(value)
      ? Object.fromEntries(Object.entries(value).sort(([a], [b]) => (a < b ? -1 : 1)))
      : value,
  );
}
