import { toText } from '../definition-text';
import { factsOf, FindQuestion } from './describe';
import { DraftItem, walk } from './draft-items';

export interface Content {
  readonly title: string;
  readonly item: readonly DraftItem[];
}

export interface Detail {
  readonly label: string;
  /** Missing when there was nothing before, or nothing is left. */
  readonly before?: string;
  readonly after?: string;
}

export interface Change {
  readonly kind: 'Added' | 'Removed' | 'Changed';
  readonly name: string;
  readonly details: readonly Detail[];
}

interface Entry {
  readonly item: DraftItem;
  /** The key of the section around it, or an empty text at the top level. */
  readonly parent: string;
}

/** What changes for patients when the draft is published: first in the order of the draft, then what is removed. */
export function compare(before: Content, after: Content): readonly Change[] {
  const [old, now] = [entriesOf(before.item), entriesOf(after.item)];
  const [findOld, findNow] = [finderOf(before.item), finderOf(after.item)];
  const moved = movedKeys(old, now);
  const nameOf = (entries: ReadonlyMap<string, Entry>, key: string) => {
    const item = entries.get(key)?.item;
    return item?.text?.trim() ? item.text : (item?.linkId ?? '');
  };
  const place = (entries: ReadonlyMap<string, Entry>, entry: Entry) =>
    entry.parent === '' ? 'The top level' : nameOf(entries, entry.parent);

  const changes: Change[] = [];
  if (before.title !== after.title) {
    const details = [{ label: 'Title', before: before.title, after: after.title }];
    changes.push({ kind: 'Changed', name: 'Title', details });
  }
  for (const [key, entry] of now) {
    const name = nameOf(now, key);
    const previous = old.get(key);
    if (!previous) {
      const details = [...factsOf(entry.item, findNow)]
        .filter(([label]) => label !== 'Text')
        .map(([label, text]) => ({ label, after: text }));
      changes.push({ kind: 'Added', name, details });
      continue;
    }
    const details: Detail[] = detailsOf(previous.item, entry.item, findOld, findNow);
    if (previous.parent !== entry.parent) {
      details.push({ label: 'Place', before: place(old, previous), after: place(now, entry) });
    } else if (moved.has(key)) {
      details.push({ label: 'Order', after: 'Another position in the same list' });
    }
    if (details.length > 0) changes.push({ kind: 'Changed', name, details });
  }
  for (const key of old.keys()) {
    if (!now.has(key)) changes.push({ kind: 'Removed', name: nameOf(old, key), details: [] });
  }
  return changes;
}

function detailsOf(
  before: DraftItem,
  after: DraftItem,
  findOld: FindQuestion,
  findNow: FindQuestion,
): Detail[] {
  const [old, now] = [factsOf(before, findOld), factsOf(after, findNow)];
  const labels = new Set([...old.keys(), ...now.keys()]);
  const details: Detail[] = [...labels]
    .filter((label) => old.get(label) !== now.get(label))
    .map((label) => ({ label, before: old.get(label), after: now.get(label) }));
  // A new text of a question also changes the words of each condition on it, but the condition is the same.
  const same = (a: DraftItem, b: DraftItem) =>
    toText([a.enableWhen ?? [], a.enableBehavior ?? '']) ===
    toText([b.enableWhen ?? [], b.enableBehavior ?? '']);
  const real = details.filter(({ label }) => label !== 'Shown only when' || !same(before, after));
  // Something without words, such as the code system of an option. The author must know that there is more.
  if (real.length === 0 && details.length === 0 && ownText(before) !== ownText(after)) {
    real.push({ label: 'Details', after: 'Something that only the JSON view shows' });
  }
  return real;
}

/** False has the same effect as a missing field. */
function ownText(item: DraftItem): string {
  const { required, repeats, ...own } = item;
  return toText([
    { ...own, item: undefined, ...(required && { required }), ...(repeats && { repeats }) },
  ]);
}

/** The same linkId twice is a mistake that a draft can contain, so the second one gets another key. */
function entriesOf(items: readonly DraftItem[]): ReadonlyMap<string, Entry> {
  const entries = new Map<string, Entry>();
  const keys = new Map<string, string>();
  for (const { item, path } of walk(items)) {
    let key = item.linkId;
    while (entries.has(key)) key += '#';
    keys.set(path.join('.'), key);
    entries.set(key, { item, parent: keys.get(path.slice(0, -1).join('.')) ?? '' });
  }
  return entries;
}

function finderOf(items: readonly DraftItem[]): FindQuestion {
  const byId = new Map(walk(items).map(({ item }) => [item.linkId, item]));
  return (linkId) => byId.get(linkId);
}

/** The smallest set of items that, moved inside their list, explains the new order. */
function movedKeys(
  old: ReadonlyMap<string, Entry>,
  now: ReadonlyMap<string, Entry>,
): ReadonlySet<string> {
  const positions = new Map([...old.keys()].map((key, index) => [key, index]));
  const lists = new Map<string, string[]>();
  for (const [key, { parent }] of now) {
    if (old.get(key)?.parent !== parent) continue;
    lists.set(parent, [...(lists.get(parent) ?? []), key]);
  }
  const moved = new Set<string>();
  for (const keys of lists.values()) {
    const kept = longestIncreasing(keys.map((key) => positions.get(key) ?? 0));
    keys.forEach((key, index) => {
      if (!kept.has(index)) moved.add(key);
    });
  }
  return moved;
}

/** The indexes of one longest increasing subsequence. A list has at most 300 items, so a simple way is enough. */
function longestIncreasing(values: readonly number[]): ReadonlySet<number> {
  const length: number[] = [];
  const previous: number[] = [];
  let best = -1;
  values.forEach((value, index) => {
    length[index] = 1;
    previous[index] = -1;
    for (let earlier = 0; earlier < index; earlier++) {
      const candidate = (length[earlier] ?? 0) + 1;
      if ((values[earlier] ?? 0) < value && candidate > (length[index] ?? 0)) {
        length[index] = candidate;
        previous[index] = earlier;
      }
    }
    if ((length[index] ?? 0) > (length[best] ?? 0)) best = index;
  });
  const kept = new Set<number>();
  for (let index = best; index >= 0; index = previous[index] ?? -1) kept.add(index);
  return kept;
}
