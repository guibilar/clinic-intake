import {
  Answer,
  Condition,
  evaluate,
  FormDefinition,
  FormItem,
  ItemType,
  Operator,
  ResponseItem,
} from '../src/index';
import { EvaluationCase, TODAY } from './contracts';

export interface GeneratedForm {
  readonly item: readonly FormItem[];
  readonly cases: readonly Omit<EvaluationCase, 'name'>[];
}

const MIN = 'http://hl7.org/fhir/StructureDefinition/minValue';
const MAX = 'http://hl7.org/fhir/StructureDefinition/maxValue';
const NOT_IN_FUTURE = 'https://example.org/clinic-intake/fhir/not-in-future';
const LOOKUP = 'https://example.org/clinic-intake/fhir/lookup-source';
const TYPES = [
  'boolean',
  'integer',
  'decimal',
  'date',
  'string',
  'text',
  'choice',
  'open-choice',
] as const;
const VALUES = {
  boolean: [true, false],
  integer: [-3, 0, 1, 2, 5, 40],
  decimal: [-0.5, 0, 0.1, 0.3, 1, 2.000001],
  date: ['1999-12-31', '2000-02-29', '2010-06-01', '2024-01-01', '2026-01-02'],
  text: ['a', 'A', ' a ', 'long text', ''],
  choice: ['a', 'b', 'c', 'd'],
};

const RESULTS = [1191, 5640, 83367].map((code) => ({
  system: 'http://www.nlm.nih.gov/research/umls/rxnorm',
  code: String(code),
  display: `Result ${String(code)}`,
}));
const BAD_RESULTS = [
  { code: '1191', display: 'No system' },
  { ...RESULTS[0], display: ' ' },
];

type QuestionType = (typeof TYPES)[number];

/** Random valid forms with random answers, right and wrong. The same seed always gives the same result. */
export function generate(seed: number, forms: number, casesPerForm: number): GeneratedForm[] {
  const random = randomNumbers(seed);
  const chance = (probability: number) => random() < probability;
  const pick = <T>(list: readonly T[]): T => list[Math.floor(random() * list.length)] as T;
  const times = <T>(count: number, make: (index: number) => T) =>
    Array.from({ length: count }, (_, i) => make(i));

  const valueOf = (type: QuestionType, prefix: 'value' | 'answer') => {
    switch (type) {
      case 'boolean':
        return { [`${prefix}Boolean`]: pick(VALUES.boolean) };
      case 'integer':
        return { [`${prefix}Integer`]: pick(VALUES.integer) };
      case 'decimal':
        return { [`${prefix}Decimal`]: pick(VALUES.decimal) };
      case 'date':
        return { [`${prefix}Date`]: pick(VALUES.date) };
      case 'choice':
        // A condition can use only an option that exists.
        return {
          [`${prefix}Coding`]: {
            code: pick(prefix === 'answer' ? ['a', 'b', 'c'] : VALUES.choice),
          },
        };
      case 'open-choice':
        return chance(0.4)
          ? { valueString: pick(VALUES.text) }
          : { valueCoding: pick(chance(0.9) ? RESULTS : BAD_RESULTS) };
      default:
        // A condition cannot have an empty text.
        return {
          [`${prefix}String`]: pick(prefix === 'answer' ? VALUES.text.slice(0, -1) : VALUES.text),
        };
    }
  };

  const conditionOn = (question: FormItem): Condition => {
    const type = question.type as QuestionType;
    const ordered = type === 'integer' || type === 'decimal' || type === 'date';
    const operator = pick<Operator>(
      type === 'open-choice'
        ? ['exists']
        : ordered
          ? ['exists', '=', '!=', '>', '<', '>=', '<=']
          : ['exists', '=', '!='],
    );
    const expected = valueOf(operator === 'exists' ? 'boolean' : type, 'answer');
    return { question: question.linkId, operator, ...expected };
  };

  const makeForm = (): FormItem[] => {
    const earlier: FormItem[] = [];
    let count = 0;
    const conditions = (): Partial<FormItem> => {
      if (earlier.length === 0 || chance(0.4)) return {};
      return {
        enableWhen: times(1 + Math.floor(random() * 3), () => conditionOn(pick(earlier))),
        enableBehavior: pick(['all', 'any'] as const),
      };
    };
    const makeItem = (depth: number): FormItem => {
      const linkId = `i${++count}`;
      const common = { linkId, text: linkId, ...conditions() };
      const type: ItemType =
        depth === 1 || (depth < 4 && chance(0.2))
          ? 'group'
          : chance(0.05)
            ? 'display'
            : pick(TYPES);
      if (type === 'display') return { ...common, type };
      if (type === 'group') {
        return {
          ...common,
          type,
          item: times(1 + Math.floor(random() * 4), () => makeItem(depth + 1)),
        };
      }
      const question: FormItem = {
        ...common,
        type,
        required: chance(0.4),
        ...(type === 'choice' && {
          repeats: chance(0.5),
          answerOption: ['a', 'b', 'c'].map((code) => ({ valueCoding: { code, display: code } })),
        }),
        ...(type === 'open-choice' && {
          repeats: chance(0.5),
          extension: [{ url: LOOKUP, valueCode: 'medications' }],
        }),
        ...((type === 'string' || type === 'text' || type === 'open-choice') &&
          chance(0.5) && { maxLength: 4 }),
        ...(type === 'integer' &&
          chance(0.5) && {
            extension: [
              { url: MIN, valueInteger: 0 },
              { url: MAX, valueInteger: 5 },
            ],
          }),
        ...(type === 'decimal' && chance(0.5) && { extension: [{ url: MIN, valueDecimal: 0.1 }] }),
        ...(type === 'date' &&
          chance(0.6) && {
            extension: [
              chance(0.5)
                ? { url: MAX, valueDate: '2010-06-01' }
                : { url: NOT_IN_FUTURE, valueBoolean: true },
            ],
          }),
      };
      earlier.push(question);
      return question;
    };
    // The first section always has a question, because every form needs one.
    const first: FormItem = { linkId: 'start', type: 'group', text: 'start', item: [] };
    const question: FormItem = { linkId: 'start-q', type: 'boolean', text: 'start-q' };
    earlier.push(question);
    return [
      { ...first, item: [question] },
      ...times(1 + Math.floor(random() * 3), () => makeItem(1)),
    ];
  };

  const answersFor = (items: readonly FormItem[], answerRate: number): ResponseItem[] =>
    items.flatMap((item): ResponseItem[] => {
      if (item.type === 'group') {
        return [{ linkId: item.linkId, item: answersFor(item.item ?? [], answerRate) }];
      }
      if (item.type === 'display' || !chance(answerRate)) return [];
      const type = chance(0.05) ? pick(TYPES) : (item.type as QuestionType);
      const count = item.repeats || chance(0.03) ? 1 + Math.floor(random() * 3) : 1;
      return [
        { linkId: item.linkId, answer: times(count, () => valueOf(type, 'value') as Answer) },
      ];
    });

  /** Real clients do not send hidden answers, so most cases have none. */
  const withoutDisabled = (
    items: readonly ResponseItem[],
    enabled: ReadonlySet<string>,
  ): ResponseItem[] =>
    items
      .filter(({ linkId }) => enabled.has(linkId))
      .map((response) =>
        response.item ? { ...response, item: withoutDisabled(response.item, enabled) } : response,
      );

  return times(forms, () => {
    const item = makeForm();
    const definition = formOf(item);
    const cases = times(casesPerForm, () => {
      const mode = pick(['draft', 'submit'] as const);
      const all = answersFor(item, pick([0.5, 0.9]));
      const enabled = new Set(evaluate(definition, all, mode, TODAY).enabled);
      const answers = chance(0.75) ? withoutDisabled(all, enabled) : all;
      return { mode, answers, expected: evaluate(definition, answers, mode, TODAY) };
    });
    return { item, cases };
  });
}

export function formOf(item: readonly FormItem[]): FormDefinition {
  return {
    resourceType: 'Questionnaire',
    url: 'https://example.org/generated',
    version: '1',
    title: 'Generated',
    status: 'active',
    extension: [],
    item,
  };
}

/** mulberry32: small, and the same on every machine. */
function randomNumbers(seed: number): () => number {
  let state = seed;
  return () => {
    state = (state + 0x6d2b79f5) | 0;
    let mixed = Math.imul(state ^ (state >>> 15), 1 | state);
    mixed = (mixed + Math.imul(mixed ^ (mixed >>> 7), 61 | mixed)) ^ mixed;
    return ((mixed ^ (mixed >>> 14)) >>> 0) / 4294967296;
  };
}
