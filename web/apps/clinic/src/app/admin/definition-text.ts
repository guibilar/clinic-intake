import { DraftItem, isComplete, MAX_VALUE, MIN_VALUE } from './studio/draft-items';

/** The order in which a person reads an item. The database does not keep the order of the author. */
const FIELDS = [
  'linkId',
  'type',
  'text',
  'required',
  'repeats',
  'maxLength',
  'enableWhen',
  'enableBehavior',
  'question',
  'operator',
  'answerOption',
  'url',
  'extension',
  'item',
];

export function toText(items: readonly unknown[]): string {
  return JSON.stringify(inOrder(items), null, 2);
}

function inOrder(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(inOrder);
  if (typeof value !== 'object' || value === null) return value;
  const rank = (name: string) => {
    const index = FIELDS.indexOf(name);
    return index < 0 ? FIELDS.length : index;
  };
  return Object.fromEntries(
    Object.entries(value)
      .sort(([a], [b]) => rank(a) - rank(b))
      .map(([name, child]) => [name, inOrder(child)]),
  );
}

/** The items, or a sentence that says why the text is not a list of items. */
export function fromText(text: string): readonly unknown[] | string {
  try {
    const value: unknown = JSON.parse(text);
    if (!Array.isArray(value)) return 'The questions must be a list: [ … ].';
    // The parser keeps only the last one, and the author does not notice what is lost.
    return countFields(value) < countNames(text)
      ? 'A field appears twice in the same place. Remove one of them.'
      : value;
  } catch (error) {
    return `This is not correct JSON. ${error instanceof Error ? error.message : ''}`;
  }
}

function countFields(value: unknown): number {
  if (typeof value !== 'object' || value === null) return 0;
  const children: unknown[] = Object.values(value);
  const own = Array.isArray(value) ? 0 : children.length;
  return children.reduce<number>((sum, child) => sum + countFields(child), own);
}

/** In correct JSON, only the name of a field has a colon after it. */
function countNames(text: string): number {
  return [...text.matchAll(/"(?:[^"\\]|\\.)*"(\s*:)?/g)].filter(([, colon]) => colon).length;
}

const PROBLEMS: Partial<Record<string, string>> = {
  'condition.behavior_missing':
    'Choose if all conditions must be true, or at least one (enableBehavior).',
  'condition.not_earlier': 'A condition can refer only to an earlier question.',
  'condition.operator_not_allowed': 'This test does not work with this type of question.',
  'condition.too_many': 'An item can have at most 10 conditions.',
  'condition.unknown_option':
    'A condition or flag names an option that the question does not have.',
  'condition.unknown_question': 'A condition refers to a question that does not exist.',
  'condition.wrong_type': 'The value in a condition or flag does not fit the question.',
  'flag.not_allowed': 'Only a question can have a flag.',
  'item.children_not_allowed': 'Only a section can contain items.',
  'item.duplicate_link_id': 'Another item has the same ID (linkId).',
  'item.empty_section': 'This section has no items.',
  'item.repeats_not_allowed':
    'Only a choice question or a search can have several answers (repeats).',
  'item.required_not_allowed': 'Only a question can be required.',
  'item.top_level_not_section': 'The top level can contain only sections.',
  'autofill.not_allowed': 'Only a date question can ask for the date of birth, and only once.',
  'limit.duplicate': 'A limit appears twice.',
  'limit.inconsistent': 'The minimum is above the maximum.',
  'limit.not_allowed': 'This type of question cannot have this limit.',
  'limit.wrong_type': 'The limit does not fit the type of the question.',
  'lookup.not_allowed': 'Only a search question can have a source (lookup-source).',
  'lookup.required': 'A search question needs exactly one source (lookup-source).',
  'definition.no_questions': 'There are no questions.',
  'definition.shape':
    'A field is missing, unknown, or has a wrong value. Compare your items with a published form.',
  'definition.too_deep': 'The sections are nested too deeply.',
  'definition.too_large': 'The form is too large.',
  'definition.too_many_items': 'A form can have at most 300 items.',
  'option.duplicate': 'Two options have the same code.',
  'option.missing': 'A choice question needs options.',
  'option.not_allowed': 'Only a choice question can have options.',
  'option.too_many': 'A question can have at most 100 options.',
  'section.not_allowed_here': 'A shared section cannot contain another one.',
  'section.reference_invalid':
    'A reference to a shared section needs a linkId, the type group, and one extension with the section and its version.',
  'section.unknown_version': 'This version of the shared section does not exist.',
  'text.hidden_character':
    'A text has a hidden character that is not allowed. Delete the text and type it again.',
};

/** With the item, the text says which part of it is wrong. */
export function problemText(code: string, item?: DraftItem): string {
  const shape = code === 'definition.shape' && item ? shapeText(item) : null;
  return shape ?? PROBLEMS[code] ?? `The form breaks the rule ${code}.`;
}

/** The API says only that the item has a wrong shape. This finds the usual reason. */
function shapeText(item: DraftItem): string | null {
  const isEmpty = (text = '') => text.trim() === '';
  const isTooLong = (text = '') => [...text].length > 1000;
  const labels = item.answerOption?.map(({ valueCoding }) => valueCoding.display) ?? [];
  const limits = (item.extension ?? []).filter(({ url }) => url === MIN_VALUE || url === MAX_VALUE);
  if (isEmpty(item.text)) return 'Enter a text.';
  if (isTooLong(item.text)) return 'The text can have at most 1,000 characters.';
  if (labels.some(isEmpty)) return 'An option has no text.';
  if (labels.some(isTooLong)) return 'An option can have at most 1,000 characters.';
  if (item.enableWhen?.some((condition) => !isComplete(condition)))
    return 'A condition is not complete.';
  if (item.enableWhen?.some(({ answerInteger: n }) => n !== undefined && !Number.isInteger(n)))
    return 'The number in a condition must be a whole number.';
  if (limits.some(({ valueInteger: n }) => n !== undefined && !Number.isInteger(n)))
    return 'The minimum and the maximum must be whole numbers.';
  const { maxLength } = item;
  if (
    maxLength !== undefined &&
    !(Number.isInteger(maxLength) && maxLength > 0 && maxLength <= 10_000)
  )
    return 'The longest answer must have from 1 to 10,000 characters.';
  return null;
}
