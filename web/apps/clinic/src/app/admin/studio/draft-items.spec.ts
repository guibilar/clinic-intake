import {
  changeItem,
  changeList,
  DraftItem,
  isBefore,
  isComplete,
  itemAt,
  LOOKUP_SOURCE,
  MAX_VALUE,
  MIN_VALUE,
  newId,
  NOT_IN_FUTURE,
  pinExtension,
  pinOf,
  swap,
  walk,
  whyNotEditable,
  withExtension,
} from './draft-items';

const ask = (linkId: string, more: Partial<DraftItem> = {}): DraftItem => ({
  linkId,
  type: 'string',
  text: linkId,
  ...more,
});
const group = (linkId: string, ...item: DraftItem[]): DraftItem => ({
  linkId,
  type: 'group',
  text: linkId,
  item,
});

describe('draft items', () => {
  const items = [group('a', ask('a1'), group('a2', ask('a21'))), group('b', ask('b1'))];

  it('changes one item and keeps the others', () => {
    const next = changeItem(items, [0, 1, 0], { text: 'New' });
    expect(itemAt(next, [0, 1, 0])?.text).toBe('New');
    expect(next[1]).toBe(items[1]);
    expect(itemAt(items, [0, 1, 0])?.text).toBe('a21');
  });

  it('leaves no empty list, because the format has none', () => {
    const next = changeList(items, [1], () => []);
    expect(JSON.stringify(next[1])).toBe('{"linkId":"b","type":"group","text":"b"}');
  });

  it('knows which item comes first in the form', () => {
    const paths = walk(items).map(({ path }) => path);
    paths.forEach((a, i) => {
      paths.forEach((b, j) => {
        expect(isBefore(a, b), `${a.join('.')} before ${b.join('.')}`).toBe(i < j);
      });
    });
  });

  it('moves one entry', () => {
    expect(swap(['a', 'b', 'c'], 0, 1)).toEqual(['b', 'a', 'c']);
    expect(swap(['a', 'b', 'c'], 2, 1)).toEqual(['a', 'c', 'b']);
  });

  it.each([
    ['Do you smoke?', 'do-you-smoke'],
    ['  Años — “café”? ', 'anos-cafe'],
    ["Don't know", 'dont-know'],
    ['質問', 'item'],
    ['x'.repeat(90), 'x'.repeat(40)],
    [
      'What is the main reason for your visit to us today?',
      'what-is-the-main-reason-for-your-visit',
    ],
  ])('makes a readable ID from "%s"', (text, id) => {
    expect(newId(text, new Set())).toBe(id);
  });

  it('never makes an ID that is in use', () => {
    expect(newId('Pain?', new Set(['pain', 'pain-2']))).toBe('pain-3');
  });

  it('keeps the flags and puts the limits in a fixed order', () => {
    const flag = { url: 'flag' };
    const item = ask('q', { extension: [flag] });
    const future = { ...item, ...withExtension(item, NOT_IN_FUTURE, { valueBoolean: true }) };
    const both = { ...future, ...withExtension(future, MIN_VALUE, { valueDate: '2000-01-01' }) };
    expect(both.extension?.map(({ url }) => url)).toEqual([MIN_VALUE, NOT_IN_FUTURE, 'flag']);
    expect(withExtension(ask('q'), MAX_VALUE, null)).toEqual({ extension: undefined });
  });

  it('reads the reference that it writes', () => {
    const pin = { slug: 'eye-test', number: 12 };
    expect(pinOf({ ...group('s'), extension: [pinExtension(pin)] })).toEqual(pin);
    expect(pinOf(group('s'))).toBeNull();
  });

  it('knows when a condition is complete', () => {
    expect(isComplete({ question: 'q', operator: '=' })).toBe(false);
    expect(isComplete({ question: '', operator: '=', answerBoolean: true })).toBe(false);
    expect(isComplete({ question: 'q', operator: '=', answerBoolean: false })).toBe(true);
    expect(isComplete({ question: 'q', operator: '=', answerInteger: 0 })).toBe(true);
  });
});

describe('whyNotEditable', () => {
  it.each([
    ['nothing', []],
    ['an unfinished item', [{ linkId: 'a', type: 'choice' }]],
    ['an unfinished condition', [{ ...ask('a'), enableWhen: [{ question: '', operator: '=' }] }]],
    [
      'a search',
      [
        {
          ...ask('a'),
          type: 'open-choice',
          extension: [{ url: LOOKUP_SOURCE, valueCode: 'medications' }],
        },
      ],
    ],
    ['an empty list', [{ ...ask('a'), item: [], enableWhen: [], extension: [] }]],
  ])('accepts %s', (_, items) => {
    expect(whyNotEditable(items)).toBeNull();
  });

  it.each([
    ['text', ['a']],
    ['null', [null]],
    ['no linkId', [{ type: 'string' }]],
    ['no type', [{ linkId: 'a' }]],
    ['an unknown type', [{ linkId: 'a', type: 'url' }]],
    ['an unknown field', [ask('a'), group('b', { ...ask('c'), prefix: '1' } as DraftItem)]],
    ['a null field', [{ ...ask('a'), text: null }]],
    ['a wrong field', [{ ...ask('a'), required: 'yes' }]],
    ['items that are no list', [{ ...ask('a'), item: 'x' }]],
    ['an unknown field in a condition', [{ ...ask('a'), enableWhen: [{ question: 'q' }] }]],
    ['an unknown extension', [{ ...ask('a'), extension: [{ url: 'x' }] }]],
    [
      'a future rule that is off',
      [{ ...ask('a'), extension: [{ url: NOT_IN_FUTURE, valueBoolean: false }] }],
    ],
    [
      'a limit that is a text',
      [{ ...ask('a'), extension: [{ url: MIN_VALUE, valueInteger: '1' }] }],
    ],
    [
      'a search in an unknown source',
      [{ ...ask('a'), extension: [{ url: LOOKUP_SOURCE, valueCode: 'x' }] }],
    ],
    ['a name that every object has', [{ ...ask('a'), constructor: 1 }]],
  ])('refuses %s', (_, items) => {
    expect(whyNotEditable(items)).toEqual(expect.any(String));
  });

  it('refuses very deep items without a crash', () => {
    let item = ask('q');
    for (let depth = 0; depth < 1000; depth++) item = group('g', item);
    expect(whyNotEditable([item])).toContain('cannot show');
  });
});
