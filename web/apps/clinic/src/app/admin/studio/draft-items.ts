import {
  AnswerOption,
  Condition,
  Extension,
  FormItem,
  ItemType,
  Operator,
} from '@clinic-intake/form-engine';

export interface DraftExtension extends Extension {
  /** Only in a reference to a shared section. */
  readonly valueCanonical?: string;
}

/** An item that can be incomplete, or a reference to a shared section. */
export interface DraftItem extends Omit<FormItem, 'text' | 'item' | 'extension'> {
  readonly text?: string;
  readonly item?: readonly DraftItem[];
  readonly extension?: readonly DraftExtension[];
}

/** The position in each list, from the top level down. */
export type Path = readonly number[];

/** One exact version of a shared section. */
export interface Pin {
  readonly slug: string;
  readonly number: number;
}

export const MAX_DEPTH = 4;
export const MIN_VALUE = 'http://hl7.org/fhir/StructureDefinition/minValue';
export const MAX_VALUE = 'http://hl7.org/fhir/StructureDefinition/maxValue';
export const NOT_IN_FUTURE = 'https://example.org/clinic-intake/fhir/not-in-future';
export const AUTOFILL = 'https://example.org/clinic-intake/fhir/autofill';
export const FLAG_RULE = 'https://example.org/clinic-intake/fhir/flag-rule';
export const LOOKUP_SOURCE = 'https://example.org/clinic-intake/fhir/lookup-source';
const SHARED_SECTION = 'https://example.org/clinic-intake/fhir/shared-section';
const SECTION_URL = 'https://example.org/clinic-intake/sections/';

type Check = (value: unknown) => boolean;

const isText: Check = (value) => typeof value === 'string';
const isNumber: Check = (value) => typeof value === 'number';
const isBoolean: Check = (value) => typeof value === 'boolean';
const oneOf =
  (...allowed: readonly string[]): Check =>
  (value) =>
    allowed.includes(value as string);
const listOf =
  (check: Check): Check =>
  (value) =>
    Array.isArray(value) && value.every(check);
const isObject = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);
/** False for a field that has no check, also when its name is one that every object has, such as "constructor". */
const checks = (fields: Record<string, Check>, name: string, value: unknown): boolean =>
  Object.hasOwn(fields, name) && (fields[name]?.(value) ?? false);
const record =
  (required: Record<string, Check>, optional: Record<string, Check> = {}): Check =>
  (value) =>
    isObject(value) &&
    Object.entries(required).every(([name, check]) => check(value[name])) &&
    Object.entries(value).every(
      ([name, field]) => Object.hasOwn(required, name) || checks(optional, name, field),
    );

const TYPES: readonly ItemType[] = [
  'group',
  'display',
  'boolean',
  'integer',
  'decimal',
  'date',
  'string',
  'text',
  'choice',
  'open-choice',
];
const OPERATORS: readonly Operator[] = ['exists', '=', '!=', '>', '<', '>=', '<='];
const isCoding = record({ code: isText }, { system: isText, display: isText });
const isExtension: Check = (value) => {
  if (!isObject(value)) return false;
  switch (value['url']) {
    case MIN_VALUE:
    case MAX_VALUE:
      return record(
        { url: isText },
        { valueInteger: isNumber, valueDecimal: isNumber, valueDate: isText },
      )(value);
    case NOT_IN_FUTURE:
      return value['valueBoolean'] === true && Object.keys(value).length === 2;
    case AUTOFILL:
      return value['valueCode'] === 'bday' && Object.keys(value).length === 2;
    case LOOKUP_SOURCE:
      return value['valueCode'] === 'medications' && Object.keys(value).length === 2;
    // The studio shows a flag, and only the JSON view changes it.
    case FLAG_RULE:
      return listOf(isObject)(value['extension']) && Object.keys(value).length === 2;
    case SHARED_SECTION:
      return (
        readPin(value as unknown as DraftExtension) !== null && Object.keys(value).length === 2
      );
    default:
      return false;
  }
};
const FIELDS: Record<string, Check> = {
  linkId: isText,
  type: oneOf(...TYPES),
  text: isText,
  required: isBoolean,
  repeats: isBoolean,
  maxLength: isNumber,
  answerOption: listOf(record({ valueCoding: isCoding })),
  enableWhen: listOf(
    record(
      { question: isText, operator: oneOf(...OPERATORS) },
      {
        answerBoolean: isBoolean,
        answerInteger: isNumber,
        answerDecimal: isNumber,
        answerDate: isText,
        answerString: isText,
        answerCoding: isCoding,
      },
    ),
  ),
  enableBehavior: oneOf('all', 'any'),
  extension: listOf(isExtension),
};

/**
 * Null when the studio shows everything in the items. A draft can contain any JSON, and an admin must never publish
 * something that the studio hides.
 */
export function whyNotEditable(items: readonly unknown[], depth = 1): string | null {
  for (const item of items) {
    if (!isObject(item) || !isText(item['linkId'])) return 'An item has no linkId.';
    const name = `The item “${item['linkId'] as string}”`;
    if (!('type' in item)) return `${name} has no type.`;
    for (const [field, value] of Object.entries(item)) {
      if (field === 'item') {
        if (!Array.isArray(value) || depth > 2 * MAX_DEPTH)
          return `${name} has items that this view cannot show.`;
        const reason = whyNotEditable(value, depth + 1);
        if (reason) return reason;
      } else if (!checks(FIELDS, field, value)) {
        return `${name} has a field that this view cannot show: ${field}.`;
      }
    }
  }
  return null;
}

export function itemAt(items: readonly DraftItem[], path: Path): DraftItem | undefined {
  const [index, ...rest] = path;
  if (index === undefined) return undefined;
  const item = items[index];
  return rest.length === 0 ? item : itemAt(item?.item ?? [], rest);
}

export function listAt(items: readonly DraftItem[], parent: Path): readonly DraftItem[] {
  return parent.length === 0 ? items : (itemAt(items, parent)?.item ?? []);
}

/** Replaces the list in the parent. A section without items has no list, because an empty one is not allowed. */
export function changeList(
  items: readonly DraftItem[],
  parent: Path,
  change: (list: readonly DraftItem[]) => readonly DraftItem[],
): readonly DraftItem[] {
  const [index, ...rest] = parent;
  if (index === undefined) return change(items);
  return items.map((item, position) =>
    position === index
      ? { ...item, item: orNone(changeList(item.item ?? [], rest, change)) }
      : item,
  );
}

export function changeItem(
  items: readonly DraftItem[],
  path: Path,
  fields: Partial<DraftItem>,
): readonly DraftItem[] {
  return changeList(items, path.slice(0, -1), (list) =>
    list.map((item, position) => (position === path.at(-1) ? { ...item, ...fields } : item)),
  );
}

export function swap<T>(list: readonly T[], from: number, to: number): readonly T[] {
  const next = [...list];
  const [moved] = next.splice(from, 1);
  if (moved !== undefined) next.splice(to, 0, moved);
  return next;
}

export function orNone<T>(list: readonly T[]): readonly T[] | undefined {
  return list.length > 0 ? list : undefined;
}

/** All items in document order, each with its position. */
export function walk(
  items: readonly DraftItem[],
  parent: Path = [],
): { readonly item: DraftItem; readonly path: Path }[] {
  return items.flatMap((item, index) => {
    const path = [...parent, index];
    return [{ item, path }, ...walk(item.item ?? [], path)];
  });
}

export function isBefore(a: Path, b: Path): boolean {
  for (let index = 0; index < b.length; index++) {
    const [left, right] = [a[index], b[index]];
    if (left === undefined) return true;
    if (left !== right) return left < (right ?? 0);
  }
  return false;
}

export function isQuestionType(type: ItemType): boolean {
  return type !== 'group' && type !== 'display';
}

export function pinOf(item: DraftItem): Pin | null {
  for (const extension of item.extension ?? []) {
    const pin = extension.url === SHARED_SECTION ? readPin(extension) : null;
    if (pin) return pin;
  }
  return null;
}

export function pinExtension({ slug, number }: Pin): DraftExtension {
  return { url: SHARED_SECTION, valueCanonical: `${SECTION_URL}${slug}|${String(number)}` };
}

function readPin({ valueCanonical }: DraftExtension): Pin | null {
  if (typeof valueCanonical !== 'string' || !valueCanonical.startsWith(SECTION_URL)) return null;
  const parts = /^([a-z0-9-]+)\|([1-9][0-9]{0,8})$/.exec(valueCanonical.slice(SECTION_URL.length));
  return parts ? { slug: parts[1] ?? '', number: Number(parts[2]) } : null;
}

/** A readable ID from a text, such as `do-you-smoke`, that is not in use. */
export function newId(text: string, used: ReadonlySet<string>): string {
  const words = text
    .normalize('NFD')
    .replace(/\p{Mark}/gu, '')
    .toLowerCase()
    .replace(/['’]/g, '')
    .split(/[^a-z0-9]+/)
    .filter((word) => word !== '');
  let base = words[0]?.slice(0, 40) ?? 'item';
  for (const word of words.slice(1)) {
    if (base.length + 1 + word.length > 40) break;
    base += `-${word}`;
  }
  let id = base;
  for (let number = 2; used.has(id); number++) id = `${base}-${String(number)}`;
  return id;
}

/** A condition needs a question and a value before the engine can use it. */
export function isComplete(condition: Condition): boolean {
  const { question, operator, ...value } = condition;
  const given = Object.values(value).filter((part) => part !== undefined && part !== '');
  return question !== '' && (operator as string) !== '' && given.length === 1;
}

export function limitOf(item: DraftItem, url: string): string {
  const limit = item.extension?.find((extension) => extension.url === url);
  return String(limit?.valueInteger ?? limit?.valueDecimal ?? limit?.valueDate ?? '');
}

const EXTENSION_ORDER = [MIN_VALUE, MAX_VALUE, NOT_IN_FUTURE, AUTOFILL];

/** Sets, replaces, or removes one extension. The limits come first and in a fixed order, as in the seeded forms. */
export function withExtension(
  item: DraftItem,
  url: string,
  value: Omit<Extension, 'url'> | null,
): Partial<DraftItem> {
  const rank = (extension: Extension) => {
    const index = EXTENSION_ORDER.indexOf(extension.url);
    return index < 0 ? EXTENSION_ORDER.length : index;
  };
  const others = (item.extension ?? []).filter((extension) => extension.url !== url);
  const all = value ? [...others, { url, ...value }] : others;
  return { extension: orNone(all.sort((a, b) => rank(a) - rank(b))) };
}

export function labelOf({ valueCoding }: AnswerOption): string {
  return valueCoding.display ?? '';
}
