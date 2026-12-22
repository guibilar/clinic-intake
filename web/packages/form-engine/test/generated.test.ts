import { writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { expect, it } from 'vitest';
import { CONTRACTS, readContract } from './contracts';
import { generate } from './generate';

const PATH = 'fixtures/generated.json';
const SEED = 20261222;

/** The C# engine must agree with the results in this file, which come from the TypeScript engine. */
it('the generated fixtures are current (npm run fixtures:generate)', () => {
  const current = { seed: SEED, forms: generate(SEED, 60, 10) };
  if (process.env['UPDATE_FIXTURES']) {
    writeFileSync(join(CONTRACTS, PATH), `${JSON.stringify(current)}\n`);
  }
  expect(readContract(PATH)).toEqual(current);

  // Guards against a generator that no longer reaches the interesting cases.
  const codes = current.forms.flatMap(({ cases }) =>
    cases.flatMap(({ expected }) => expected.errors.map(({ code }) => code)),
  );
  expect(new Set(codes).size).toBeGreaterThanOrEqual(9);
  expect(
    current.forms
      .flatMap(({ cases }) => cases)
      .some(({ expected }) => expected.errors.length === 0),
  ).toBe(true);
});
