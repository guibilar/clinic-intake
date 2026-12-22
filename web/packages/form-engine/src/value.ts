import { AnswerErrorCode } from './errors';
import { Answer, Coding, Condition, Extension, ItemType } from './model';

export type ValueKind = 'boolean' | 'integer' | 'decimal' | 'date' | 'text' | 'coding';

/** A value in a form that `===`, `<` and `>` compare correctly within one kind. */
export interface Value {
  readonly kind: ValueKind;
  readonly key: boolean | number | string;
}

/** With at most 9 digits before and 6 after the point, a double compares exactly like the decimal it stands for. */
const MAX_NUMBER = 999_999_999;
const DECIMAL_SCALE = 1_000_000;

export function kindOf(type: ItemType): ValueKind | null {
  switch (type) {
    case 'group':
    case 'display':
      return null;
    case 'string':
    case 'text':
      return 'text';
    case 'choice':
    case 'open-choice':
      return 'coding';
    default:
      return type;
  }
}

/** A search also accepts text, so that the patient can answer without a result. */
export function accepts(type: ItemType, kind: ValueKind | undefined): boolean {
  return (
    kind !== undefined && (kindOf(type) === kind || (type === 'open-choice' && kind === 'text'))
  );
}

const RXNORM = 'http://www.nlm.nih.gov/research/umls/rxnorm';
const MAX_DISPLAY_LENGTH = 300;

/** Checks the shape of a coded result of a search. */
export function isLookupResult(coding: Coding | undefined): boolean {
  const display = coding?.display ?? '';
  return (
    coding?.system === RXNORM &&
    /^[1-9][0-9]{0,8}$/.test(coding.code) &&
    display.length <= MAX_DISPLAY_LENGTH &&
    display.trim() !== ''
  );
}

export function codingKey(coding: Coding): string {
  return `${coding.system ?? ''}|${coding.code}`;
}

/** The only value of an answer, or null when it has none or several. */
export function valueOfAnswer(answer: Answer): Value | null {
  return onlyValue([
    ['boolean', answer.valueBoolean],
    ['integer', answer.valueInteger],
    ['decimal', answer.valueDecimal],
    ['date', answer.valueDate],
    ['text', answer.valueString],
    ['coding', answer.valueCoding],
  ]);
}

export function valueOfCondition(condition: Condition): Value | null {
  return onlyValue([
    ['boolean', condition.answerBoolean],
    ['integer', condition.answerInteger],
    ['decimal', condition.answerDecimal],
    ['date', condition.answerDate],
    ['text', condition.answerString],
    ['coding', condition.answerCoding],
  ]);
}

export function valueOfLimit(extension: Extension): Value | null {
  return onlyValue([
    ['integer', extension.valueInteger],
    ['decimal', extension.valueDecimal],
    ['date', extension.valueDate],
  ]);
}

function onlyValue(
  candidates: readonly (readonly [ValueKind, boolean | number | string | Coding | undefined])[],
): Value | null {
  let found: Value | null = null;
  for (const [kind, raw] of candidates) {
    // JSON can contain null, although the types do not.
    if (raw === undefined || raw === null) continue;
    if (found) return null;
    const value = typeof raw === 'object' ? codingKey(raw) : raw;
    found = { kind, key: kind === 'text' ? String(value).trim() : value };
  }
  return found;
}

/** Why a value cannot be read as an answer of this kind, or null when it can. */
export function unreadableReason(value: Value | null, kind: ValueKind): AnswerErrorCode | null {
  if (value?.kind !== kind) return 'answer.wrong_type';
  // An empty number field in a browser gives NaN.
  if (Number.isNaN(value.key)) return 'answer.wrong_type';
  if (kind === 'integer' && !Number.isInteger(value.key)) return 'answer.wrong_type';
  if (kind === 'integer' || kind === 'decimal') {
    return Math.abs(value.key as number) > MAX_NUMBER ? 'answer.number_too_large' : null;
  }
  if (kind === 'date' && !isDate(value.key as string)) return 'answer.invalid_date';
  return null;
}

export function hasTooManyDecimals(value: Value): boolean {
  const number = value.key as number;
  return Math.round(number * DECIMAL_SCALE) / DECIMAL_SCALE !== number;
}

function isDate(text: string): boolean {
  const parts = /^([0-9]{4})-([0-9]{2})-([0-9]{2})$/.exec(text);
  if (!parts) return false;
  const [year, month, day] = parts.slice(1).map(Number) as [number, number, number];
  const leap = year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0);
  const days = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31][month - 1];
  return year > 0 && days !== undefined && day >= 1 && day <= days;
}
