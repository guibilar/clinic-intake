import { AnswerError, AnswerErrorCode } from './errors';
import { Answer, Condition, FormDefinition, FormItem, ResponseItem } from './model';
import {
  accepts,
  codingKey,
  hasTooManyDecimals,
  isLookupResult,
  kindOf,
  unreadableReason,
  Value,
  valueOfAnswer,
  valueOfCondition,
  valueOfLimit,
} from './value';

/** A draft can be incomplete. A submission needs an answer to each required question that is enabled. */
export type EvaluationMode = 'draft' | 'submit';

export interface Evaluation {
  /** The linkIds of all enabled items, in form order. */
  readonly enabled: readonly string[];
  /** Structure errors first, then at most one error for each question, in form order. */
  readonly errors: readonly AnswerError[];
}

const MIN_VALUE = 'http://hl7.org/fhir/StructureDefinition/minValue';
const MAX_VALUE = 'http://hl7.org/fhir/StructureDefinition/maxValue';
const NOT_IN_FUTURE = 'https://example.org/clinic-intake/fhir/not-in-future';

/**
 * Finds the enabled items and the errors of a set of answers. The rules are in `docs/04-form-definition.md`, and the C#
 * engine must give the same result. The definition must be a published one: this function does not check it.
 *
 * @param today The date where the patient is, as `yyyy-mm-dd`.
 */
export function evaluate(
  definition: FormDefinition,
  answers: readonly ResponseItem[],
  mode: EvaluationMode,
  today: string,
): Evaluation {
  const errors: AnswerError[] = [];
  const answersOf = readStructure(definition.item, answers, errors);
  const enabled: string[] = [];
  /** The readable answers of each enabled question so far. A disabled question has none. */
  const known = new Map<string, readonly Value[]>();

  const visit = (item: FormItem, parentEnabled: boolean): void => {
    const isEnabled = parentEnabled && conditionsHold(item, known);
    if (isEnabled) enabled.push(item.linkId);

    if (kindOf(item.type) !== null) {
      const given = answersOf.get(item.linkId) ?? [];
      if (isEnabled) {
        const { readable, error } = readAnswers(item, given, mode, today);
        known.set(item.linkId, readable);
        if (error) errors.push({ code: error, linkId: item.linkId });
      } else if (given.length > 0) {
        errors.push({ code: 'answer.disabled', linkId: item.linkId });
      }
    }
    for (const child of item.item ?? []) visit(child, isEnabled);
  };
  for (const item of definition.item) visit(item, true);

  return { enabled, errors };
}

/** Matches the answers with the structure of the form, and returns the answers of each question. */
function readStructure(
  formItems: readonly FormItem[],
  responseItems: readonly ResponseItem[],
  errors: AnswerError[],
): Map<string, readonly Answer[]> {
  const answersOf = new Map<string, readonly Answer[]>();
  const seen = new Set<string>();

  const visit = (allowed: readonly FormItem[], given: readonly ResponseItem[]): void => {
    for (const response of given) {
      const { linkId } = response;
      const item = allowed.find((candidate) => candidate.linkId === linkId);
      if (!item) {
        errors.push({ code: 'answer.unknown_item', linkId });
        continue;
      }
      if (seen.has(linkId)) {
        errors.push({ code: 'answer.duplicate_item', linkId });
        continue;
      }
      seen.add(linkId);

      const isQuestion = kindOf(item.type) !== null;
      const hasAnswers = (response.answer?.length ?? 0) > 0;
      const hasItems = (response.item?.length ?? 0) > 0;
      if ((hasAnswers && !isQuestion) || (hasItems && item.type !== 'group')) {
        errors.push({ code: 'answer.not_allowed', linkId });
      }
      if (isQuestion) answersOf.set(linkId, response.answer ?? []);
      if (item.type === 'group') visit(item.item ?? [], response.item ?? []);
    }
  };
  visit(formItems, responseItems);
  return answersOf;
}

function conditionsHold(item: FormItem, known: ReadonlyMap<string, readonly Value[]>): boolean {
  const conditions = item.enableWhen ?? [];
  if (conditions.length === 0) return true;
  const holds = (condition: Condition) => conditionHolds(condition, known.get(condition.question));
  return item.enableBehavior === 'any' ? conditions.some(holds) : conditions.every(holds);
}

function conditionHolds(condition: Condition, answers: readonly Value[] = []): boolean {
  const expected = valueOfCondition(condition)?.key;
  if (expected === undefined) return false;
  switch (condition.operator) {
    case 'exists':
      return answers.length > 0 === expected;
    case '=':
      return answers.some((answer) => answer.key === expected);
    case '!=':
      // As in FHIR R4: true when no answer is equal, so also when there is no answer.
      return !answers.some((answer) => answer.key === expected);
    case '>':
      return answers.some((answer) => answer.key > expected);
    case '<':
      return answers.some((answer) => answer.key < expected);
    case '>=':
      return answers.some((answer) => answer.key >= expected);
    case '<=':
      return answers.some((answer) => answer.key <= expected);
  }
}

function readAnswers(
  item: FormItem,
  given: readonly Answer[],
  mode: EvaluationMode,
  today: string,
): { readable: readonly Value[]; error: AnswerErrorCode | null } {
  const kind = kindOf(item.type);
  if (kind === null) return { readable: [], error: null };

  const readable: Value[] = [];
  let error: AnswerErrorCode | null = given.length > 1 && !item.repeats ? 'answer.too_many' : null;
  for (const answer of given) {
    const value = valueOfAnswer(answer);
    const unreadable = accepts(item.type, value?.kind)
      ? unreadableReason(value, value?.kind ?? kind)
      : 'answer.wrong_type';
    if (value === null || unreadable) {
      error ??= unreadable;
    } else if (value.key !== '') {
      readable.push(value);
      error ??= brokenLimit(item, answer, value, today);
    }
  }
  // A search can have a code and a text.
  if (new Set(readable.map(({ kind, key }) => `${kind} ${String(key)}`)).size < readable.length) {
    error ??= 'answer.duplicate_option';
  }
  if (mode === 'submit' && item.required && readable.length === 0) error ??= 'answer.required';
  return { readable, error };
}

function brokenLimit(
  item: FormItem,
  answer: Answer,
  value: Value,
  today: string,
): AnswerErrorCode | null {
  switch (value.kind) {
    case 'text':
      return item.maxLength !== undefined && (value.key as string).length > item.maxLength
        ? 'answer.too_long'
        : null;
    case 'coding':
      if (item.type === 'open-choice')
        return isLookupResult(answer.valueCoding) ? null : 'answer.invalid_code';
      return item.answerOption?.some((option) => codingKey(option.valueCoding) === value.key)
        ? null
        : 'answer.unknown_option';
    case 'decimal':
      return hasTooManyDecimals(value)
        ? 'answer.too_many_decimals'
        : brokenRange(item, value, today);
    default:
      return brokenRange(item, value, today);
  }
}

function brokenRange(item: FormItem, value: Value, today: string): AnswerErrorCode | null {
  for (const extension of item.extension ?? []) {
    if (extension.url === NOT_IN_FUTURE && value.key > today) return 'answer.in_future';
    const limit = valueOfLimit(extension);
    if (!limit) continue;
    if (extension.url === MIN_VALUE && value.key < limit.key) return 'answer.below_minimum';
    if (extension.url === MAX_VALUE && value.key > limit.key) return 'answer.above_maximum';
  }
  return null;
}
