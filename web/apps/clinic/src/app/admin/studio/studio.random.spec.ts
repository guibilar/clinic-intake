import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import cardiology from '../../../../../../../contracts/forms/cardiology/3.json';
import { toText } from '../definition-text';
import { compare } from './compare';
import { DraftItem, walk } from './draft-items';
import { Studio } from './studio';

/** The same numbers for the same seed, so a failure can be repeated. */
function randomOf(seed: number): () => number {
  let state = seed;
  return () => {
    state = (state * 1_103_515_245 + 12_345) % 2_147_483_648;
    return state / 2_147_483_648;
  };
}

const VALUES: readonly unknown[] = [
  null,
  '',
  ' ',
  'smokes',
  0,
  -1,
  1.5,
  true,
  false,
  [],
  {},
  [{}],
  'group',
  'choice',
  'date',
  '<',
  'exists',
];

/** Changes, removes, or copies some of the fields and entries at any depth. */
function damage(value: unknown, random: () => number, rate: number): unknown {
  if (random() < rate) return VALUES[Math.floor(random() * VALUES.length)];
  if (Array.isArray(value)) {
    const list = value.flatMap((entry) =>
      random() < rate ? [] : random() < rate ? [entry, entry] : [damage(entry, random, rate)],
    );
    return random() < rate ? list.reverse() : list;
  }
  if (typeof value !== 'object' || value === null) return value;
  return Object.fromEntries(
    Object.entries(value)
      .filter(() => random() >= rate)
      .map(([name, field]) => [name, damage(field, random, rate)]),
  );
}

describe('Studio with damaged drafts', () => {
  it('shows each draft completely, or says that it cannot', () => {
    TestBed.configureTestingModule({
      providers: [Studio, provideHttpClient(), provideHttpClientTesting()],
    });
    const studio = TestBed.inject(Studio);
    const published = { title: 'T', item: cardiology.item as unknown as DraftItem[] };
    let shown = 0;
    for (let seed = 1; seed <= 1500; seed++) {
      const random = randomOf(seed);
      const damaged = damage(cardiology.item, random, [0.002, 0.01, 0.05][seed % 3] ?? 0);
      const text = toText(Array.isArray(damaged) ? damaged : []);
      studio.saved.set({ title: 'T', text, revision: '' });
      if (studio.obstacle() !== null) continue;
      shown++;
      try {
        const state = studio.preview();
        state.definition.item.forEach((section) => state.showErrors(section));
        compare(published, { title: 'T', item: studio.items() });
        for (const { item, path } of walk(studio.items())) {
          studio.conditionTexts(item);
          studio.questionsBefore(path);
          studio.nameOf(item);
          // Writing the same value changes nothing else in the draft.
          studio.setFields(path, { text: item.text });
        }
        expect(studio.text()).toBe(text);
        // Only the same content has no changes.
        if (compare(published, { title: 'T', item: studio.items() }).length === 0) {
          const plain = (items: string) =>
            items.replaceAll(/\s*"(required|repeats)": false,?/g, '');
          expect(plain(text)).toBe(plain(toText(published.item)));
        }
      } catch (error) {
        throw new Error(`Seed ${String(seed)}: ${String(error)}\n${text}`, { cause: error });
      }
    }
    expect(shown).toBeGreaterThan(200);
    expect(shown).toBeLessThan(1500);
  });
});
