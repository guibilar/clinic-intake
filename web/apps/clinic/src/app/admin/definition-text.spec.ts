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
});
