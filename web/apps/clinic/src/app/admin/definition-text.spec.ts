import { fromText, toText } from './definition-text';

describe('definition text', () => {
  it('shows the fields in the order in which a person reads them', () => {
    const items = [{ item: [{ text: 'Q', linkId: 'q' }], custom: 1, text: 'S', linkId: 's' }];
    const text = toText(items);
    expect(JSON.parse(text)).toEqual(items);
    expect([...text.matchAll(/"(\w+)":/g)].map(([, name]) => name)).toEqual([
      'linkId',
      'text',
      'item',
      'linkId',
      'text',
      'custom',
    ]);
  });

  it('reads a list only', () => {
    expect(fromText('[1]')).toEqual([1]);
    expect(fromText('{}')).toContain('must be a list');
    expect(fromText('[')).toContain('not correct JSON');
  });

  it('refuses a field that appears twice, but not text that looks like one', () => {
    expect(fromText('[{"a":1,"b":{"c":1},"a":2}]')).toContain('twice');
    const text = String.raw`[{"a" : "\"b\": {\\", "c":["d", {"a":"x:"}]}]`;
    expect(fromText(text)).toEqual(JSON.parse(text));
  });
});
