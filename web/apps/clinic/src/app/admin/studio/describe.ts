import { Condition, Extension, ItemType, Operator } from '@clinic-intake/form-engine';
import { formatDate } from '@clinic-intake/form-view';
import {
  DraftItem,
  FLAG_RULE,
  limitOf,
  MAX_VALUE,
  MIN_VALUE,
  AUTOFILL,
  NOT_IN_FUTURE,
  pinOf,
} from './draft-items';

/** Finds a question by its linkId, for the text of a condition. */
export type FindQuestion = (linkId: string) => DraftItem | undefined;

const TYPE_NAMES: Record<ItemType, string> = {
  group: 'Section',
  display: 'Information',
  boolean: 'Yes or no',
  integer: 'Whole number',
  decimal: 'Number with decimals',
  date: 'Date',
  string: 'One line of text',
  text: 'Several lines of text',
  choice: 'One choice',
  'open-choice': 'Medication search',
};

export function typeName(item: DraftItem): string {
  if (pinOf(item)) return 'Shared section';
  if (item.type === 'choice' && item.repeats) return 'Several choices';
  if (item.type === 'open-choice' && item.repeats) return 'Medication search, several answers';
  return TYPE_NAMES[item.type];
}

export function operatorName(operator: Operator, type: ItemType | undefined): string {
  const isDate = type === 'date';
  switch (operator) {
    case 'exists':
      return 'has an answer';
    case '=':
      return 'is';
    case '!=':
      return 'is not';
    case '>':
      return isDate ? 'is after' : 'is more than';
    case '<':
      return isDate ? 'is before' : 'is less than';
    case '>=':
      return isDate ? 'is on or after' : 'is at least';
    case '<=':
      return isDate ? 'is on or before' : 'is at most';
  }
}

export function conditionText(condition: Condition, find: FindQuestion): string {
  const question = find(condition.question);
  const name = quote(question?.text ?? condition.question);
  return `${name} ${comparison(condition.operator, condition, question)}`;
}

function comparison(operator: Operator, value: Partial<Condition>, question?: DraftItem): string {
  if (operator === 'exists')
    return value.answerBoolean === false ? 'has no answer' : 'has an answer';
  return `${operatorName(operator, question?.type)} ${valueText(value, question)}`;
}

function valueText(value: Partial<Condition>, question?: DraftItem): string {
  const { answerBoolean, answerCoding, answerDate, answerString } = value;
  const number = value.answerInteger ?? value.answerDecimal;
  if (answerBoolean !== undefined) return quote(answerBoolean ? 'Yes' : 'No');
  if (answerCoding) {
    const option = question?.answerOption?.find(
      ({ valueCoding: { system, code } }) =>
        code === answerCoding.code && (system ?? '') === (answerCoding.system ?? ''),
    );
    return quote(option?.valueCoding.display ?? answerCoding.code);
  }
  if (answerDate !== undefined) return formatDate(answerDate);
  if (answerString !== undefined) return quote(answerString);
  return number === undefined ? '…' : String(number);
}

/** What a clinician sees, and when. */
export function flagTexts(item: DraftItem): string[] {
  return (item.extension ?? [])
    .filter(({ url }) => url === FLAG_RULE)
    .map(({ extension: parts = [] }) => {
      const part = (url: string): Partial<Extension> => parts.find((p) => p.url === url) ?? {};
      const answer = part('answer');
      const when = comparison(
        (part('operator').valueCode ?? '=') as Operator,
        {
          answerBoolean: answer.valueBoolean,
          answerInteger: answer.valueInteger,
          answerDecimal: answer.valueDecimal,
          answerDate: answer.valueDate,
          answerString: answer.valueString,
          answerCoding: answer.valueCoding,
        },
        item,
      );
      const severity = part('severity').valueCode ?? '';
      return `${quote(part('message').valueString ?? '')} (${severity}) when the answer ${when}`;
    });
}

/** The properties of an item in words, without the items in it. */
export function factsOf(item: DraftItem, find: FindQuestion): ReadonlyMap<string, string> {
  const facts = new Map<string, string>();
  const pin = pinOf(item);
  const set = (label: string, text: string | undefined) => {
    if (text) facts.set(label, text);
  };
  set('Text', item.text);
  set('Type', typeName(item));
  set('Version', pin ? `${pin.slug}, version ${String(pin.number)}` : undefined);
  set('Required', item.required ? 'Yes' : undefined);
  set(
    'Options',
    item.answerOption?.map(({ valueCoding: c }) => `${c.display ?? ''} [${c.code}]`).join(', '),
  );
  set(
    'Longest answer',
    item.maxLength === undefined ? undefined : `${String(item.maxLength)} characters`,
  );
  const isDate = item.type === 'date';
  for (const [label, url] of [
    [isDate ? 'Earliest date' : 'Minimum', MIN_VALUE],
    [isDate ? 'Latest date' : 'Maximum', MAX_VALUE],
  ] as const) {
    const limit = limitOf(item, url);
    set(label, isDate && limit ? formatDate(limit) : limit);
  }
  set(
    'Future dates',
    item.extension?.some(({ url }) => url === NOT_IN_FUTURE) ? 'Not allowed' : '',
  );
  set(
    'Filled by the browser',
    item.extension?.some(({ url }) => url === AUTOFILL) ? 'Date of birth' : '',
  );
  const conditions = item.enableWhen?.map((condition) => conditionText(condition, find)) ?? [];
  set('Shown only when', conditions.join(item.enableBehavior === 'any' ? ', or ' : ', and '));
  set('Flags', flagTexts(item).join('; '));
  return facts;
}

export function quote(text: string): string {
  return `“${text}”`;
}
