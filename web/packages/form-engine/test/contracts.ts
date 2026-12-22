import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { AnswerError, EvaluationMode, FormDefinition, ResponseItem } from '../src/index';

export const CONTRACTS = join(import.meta.dirname, '../../../../contracts');

export interface EvaluationFixture {
  readonly description: string;
  readonly definition: FormDefinition;
  readonly cases: readonly EvaluationCase[];
}

export interface EvaluationCase {
  readonly name: string;
  readonly mode: EvaluationMode;
  /** Only where the result depends on it. */
  readonly today?: string;
  readonly answers: readonly ResponseItem[];
  readonly expected: {
    readonly enabled: readonly string[];
    readonly errors: readonly AnswerError[];
  };
}

/** For cases that do not name a day. The C# tests use the same one. */
export const TODAY = '2026-01-01';

export function readContract<T>(path: string): T {
  return JSON.parse(readFileSync(join(CONTRACTS, path), 'utf8')) as T;
}

export function listContracts(folder: string): string[] {
  return readdirSync(join(CONTRACTS, folder), { recursive: true, encoding: 'utf8' })
    .filter((name) => name.endsWith('.json'))
    .sort()
    .map((name) => `${folder}/${name}`);
}
