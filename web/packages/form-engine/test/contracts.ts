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
  readonly answers: readonly ResponseItem[];
  readonly expected: {
    readonly enabled: readonly string[];
    readonly errors: readonly AnswerError[];
  };
}

export function readContract<T>(path: string): T {
  return JSON.parse(readFileSync(join(CONTRACTS, path), 'utf8')) as T;
}

export function listContracts(folder: string): string[] {
  return readdirSync(join(CONTRACTS, folder), { recursive: true, encoding: 'utf8' })
    .filter((name) => name.endsWith('.json'))
    .sort()
    .map((name) => `${folder}/${name}`);
}
