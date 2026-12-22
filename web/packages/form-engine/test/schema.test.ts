import { Ajv2020 } from 'ajv/dist/2020';
import { describe, expect, it } from 'vitest';
import { EvaluationFixture, listContracts, readContract } from './contracts';

interface ShapeFixture {
  readonly base: object;
  readonly accepted: readonly { readonly name: string; readonly definition: unknown }[];
  readonly cases: readonly { readonly name: string; readonly definition: unknown }[];
}

interface RulesFixture {
  readonly cases: readonly { readonly name: string; readonly item: unknown }[];
}

const isValid = new Ajv2020({ strict: true, strictRequired: false }).compile(
  readContract<object>('form-definition.schema.json'),
);
const expectValid = (definition: unknown) => {
  isValid(definition);
  expect(isValid.errors ?? []).toEqual([]);
};

describe('the JSON Schema', () => {
  const shape = readContract<ShapeFixture>('fixtures/definitions/shape.json');
  const rules = readContract<RulesFixture>('fixtures/definitions/rules.json');

  it('accepts the base of the shape cases', () => {
    expectValid(shape.base);
  });

  it.each(shape.accepted)('accepts: $name', ({ definition }) => {
    expectValid(definition);
  });

  it.each(shape.cases)('rejects: $name', ({ definition }) => {
    expect(isValid(definition)).toBe(false);
  });

  it.each(rules.cases)('accepts the shape of: $name', ({ item }) => {
    expectValid({ ...shape.base, item });
  });

  it.each(listContracts('forms'))('accepts %s', (path) => {
    expectValid(readContract(path));
  });

  it.each(listContracts('fixtures/evaluation'))('accepts the definition of %s', (path) => {
    expectValid(readContract<EvaluationFixture>(path).definition);
  });
});
