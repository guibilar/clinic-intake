import { describe, expect, it } from 'vitest';
import { evaluate } from '../src/index';
import { EvaluationFixture, listContracts, readContract, TODAY } from './contracts';

describe.each(listContracts('fixtures/evaluation'))('%s', (path) => {
  const fixture = readContract<EvaluationFixture>(path);

  it.each(fixture.cases)('$name', ({ mode, today = TODAY, answers, expected }) => {
    // The flags of a case are for the server engine only.
    const { enabled, errors } = expected;
    expect(evaluate(fixture.definition, answers, mode, today)).toEqual({ enabled, errors });
  });
});
