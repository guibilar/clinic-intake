import cardiology from '../../../../../../../contracts/forms/cardiology/3.json';
import { compare } from './compare';
import { DraftItem, MIN_VALUE, pinExtension, swap } from './draft-items';

const ask = (linkId: string, more: Partial<DraftItem> = {}): DraftItem => ({
  linkId,
  type: 'boolean',
  text: `Ask ${linkId}`,
  ...more,
});
const group = (linkId: string, ...item: DraftItem[]): DraftItem => ({
  linkId,
  type: 'group',
  text: `Group ${linkId}`,
  item,
});
const changesOf = (before: readonly DraftItem[], after: readonly DraftItem[]) =>
  compare({ title: 'T', item: before }, { title: 'T', item: after });

describe('compare', () => {
  it('finds nothing in the same form', () => {
    const item = cardiology.item as unknown as DraftItem[];
    expect(changesOf(item, structuredClone(item))).toEqual([]);
  });

  it('describes a new question in words', () => {
    const before = [group('s', ask('smokes'))];
    const added = ask('many', {
      type: 'integer',
      required: true,
      extension: [{ url: MIN_VALUE, valueInteger: 0 }],
      enableWhen: [{ question: 'smokes', operator: '=', answerBoolean: true }],
    });
    expect(changesOf(before, [group('s', ask('smokes'), added)])).toEqual([
      {
        kind: 'Added',
        name: 'Ask many',
        details: [
          { label: 'Type', after: 'Whole number' },
          { label: 'Required', after: 'Yes' },
          { label: 'Minimum', after: '0' },
          { label: 'Shown only when', after: '“Ask smokes” is “Yes”' },
        ],
      },
    ]);
  });

  it('shows the text before and after, and the title', () => {
    const changes = compare(
      { title: 'Old', item: [group('s', ask('q'))] },
      { title: 'New', item: [group('s', ask('q', { text: 'Other', required: true }))] },
    );
    expect(changes).toEqual([
      {
        kind: 'Changed',
        name: 'Title',
        details: [{ label: 'Title', before: 'Old', after: 'New' }],
      },
      {
        kind: 'Changed',
        name: 'Other',
        details: [
          { label: 'Text', before: 'Ask q', after: 'Other' },
          { label: 'Required', before: undefined, after: 'Yes' },
        ],
      },
    ]);
  });

  it('names only the question that moved', () => {
    const list = ['a', 'b', 'c', 'd'].map((id) => ask(id));
    const changes = changesOf([group('s', ...list)], [group('s', ...swap(list, 3, 0))]);
    expect(changes.map(({ name }) => name)).toEqual(['Ask d']);
    expect(changes[0]?.details[0]?.label).toBe('Order');
  });

  it('sees a question that moved to another section, and no other move', () => {
    const before = [group('s', ask('a'), ask('b')), group('t', ask('c'))];
    const after = [group('s', ask('b')), group('t', ask('c'), ask('a'))];
    expect(changesOf(before, after)).toEqual([
      {
        kind: 'Changed',
        name: 'Ask a',
        details: [{ label: 'Place', before: 'Group s', after: 'Group t' }],
      },
    ]);
  });

  it('lists what is removed at the end', () => {
    const before = [group('s', ask('a'), ask('b')), group('t', ask('c'))];
    expect(changesOf(before, [group('s', ask('b'))])).toEqual(
      ['Ask a', 'Group t', 'Ask c'].map((name) => ({ kind: 'Removed', name, details: [] })),
    );
  });

  it('does not repeat a new question text in the items that depend on it', () => {
    const shown = ask('b', {
      enableWhen: [{ question: 'a', operator: 'exists', answerBoolean: true }],
    });
    const changes = changesOf([ask('a'), shown], [ask('a', { text: 'New' }), shown]);
    expect(changes.map(({ name }) => name)).toEqual(['New']);
  });

  it('sees another version of a shared section', () => {
    const at = (number: number): DraftItem => ({
      linkId: 'm',
      type: 'group',
      extension: [pinExtension({ slug: 'medications', number })],
    });
    expect(changesOf([at(1)], [at(2)])[0]?.details).toEqual([
      { label: 'Version', before: 'medications, version 1', after: 'medications, version 2' },
    ]);
  });

  it('never hides a change that it has no words for', () => {
    const option = (system: string) =>
      ask('q', {
        type: 'choice',
        answerOption: [{ valueCoding: { system, code: 'x', display: 'X' } }],
      });
    expect(changesOf([option('a')], [option('b')])[0]?.details[0]?.after).toContain('JSON view');
    expect(changesOf([ask('q')], [ask('q', { required: false })])).toEqual([]);
  });

  it('works for a draft with the same linkId twice', () => {
    const changes = changesOf([ask('a')], [ask('a'), ask('a', { text: 'Second' })]);
    expect(changes.map(({ kind, name }) => `${kind} ${name}`)).toEqual(['Added Second']);
  });
});
