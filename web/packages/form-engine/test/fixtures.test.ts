import { describe, expect, it } from 'vitest';
import { evaluate } from '../src/index';
import { EvaluationFixture, listContracts, readContract } from './contracts';

describe.each(listContracts('fixtures/evaluation'))('%s', (path) => {
  const fixture = readContract<EvaluationFixture>(path);

  it.each(fixture.cases)('$name', ({ mode, answers, expected }) => {
    // The flags of a case are for the server engine only.
    const { enabled, errors } = expected;
    expect(evaluate(fixture.definition, answers, mode)).toEqual({ enabled, errors });
  });
});
