import { evaluate, FormDefinition, FormItem, ResponseItem } from '@clinic-intake/form-engine';
import generated from '../../../../../../contracts/fixtures/generated.json';
import { formOf } from '../../testing/form-of';
import { FormState } from './form-state';

const item = (linkId: string, type: string, more: Partial<FormItem> = {}): FormItem => ({
  linkId,
  type: type as FormItem['type'],
  text: linkId,
  ...more,
});

const form: FormDefinition = formOf([
  item('first', 'group', {
    item: [
      item('smokes', 'boolean', { required: true }),
      item('per-day', 'integer', {
        enableWhen: [{ question: 'smokes', operator: '=', answerBoolean: true }],
        extension: [{ url: 'http://hl7.org/fhir/StructureDefinition/maxValue', valueInteger: 200 }],
      }),
    ],
  }),
  item('second', 'group', {
    enableWhen: [{ question: 'smokes', operator: '=', answerBoolean: true }],
    item: [item('note', 'text')],
  }),
  item('third', 'group', { item: [item('photo', 'attachment', { required: true })] }),
]);

interface Generated {
  readonly item: readonly FormItem[];
  readonly cases: readonly { readonly answers: readonly ResponseItem[] }[];
}

const LIMITS = [
  'answer.above_maximum',
  'answer.below_minimum',
  'answer.in_future',
  'answer.too_long',
  'answer.too_many_decimals',
];
/** After every date of the generated answers, and before the clock of any computer that runs this. */
const TODAY = '2026-02-01';
const IMPOSSIBLE = [
  'answer.unknown_option',
  'answer.duplicate_option',
  'answer.too_many',
  'answer.wrong_type',
];

describe('FormState', () => {
  let state: FormState;
  beforeEach(() => (state = new FormState(form, [])));

  const smoke = (value: boolean) => {
    state.setAnswers('smokes', [{ valueBoolean: value }]);
  };

  it('gives a draft that the API accepts, and the same state after a reload', () => {
    let cases = 0;
    for (const { item: items, cases: responses } of generated.forms as unknown as Generated[]) {
      const definition = formOf(items);
      for (const { answers } of responses) {
        const saved = new FormState(definition, answers);
        const codes = evaluate(definition, answers, 'draft', TODAY).errors.map(
          (error) => error.code,
        );
        // Options and the number of answers are fixed by the page, so a patient cannot cause these.
        if (codes.some((code) => IMPOSSIBLE.includes(code))) continue;
        cases++;
        const sent = saved.response();
        const refused = evaluate(definition, sent, 'draft', TODAY).errors.filter(
          ({ code }) => !LIMITS.includes(code),
        );
        expect(refused).toEqual([]);
        expect([...saved.enabled()]).toEqual(evaluate(definition, sent, 'draft', TODAY).enabled);
        expect(new FormState(definition, sent).response()).toEqual(sent);
      }
    }
    expect(cases).toBeGreaterThan(100);
  });

  it('shows a step only while its section applies', () => {
    expect(state.steps().map((step) => step.number)).toEqual([1, 3]);
    smoke(true);
    expect(state.steps().map((step) => step.number)).toEqual([1, 2, 3]);
  });

  it('keeps an answer that no longer applies, but does not send it', () => {
    smoke(true);
    state.setAnswers('per-day', [{ valueInteger: 5 }]);
    smoke(false);
    expect(state.response()).toEqual([
      { linkId: 'first', item: [{ linkId: 'smokes', answer: [{ valueBoolean: false }] }] },
    ]);
    smoke(true);
    expect(JSON.stringify(state.response())).toContain('"valueInteger":5');
  });

  it('sends an answer over a limit, but not one that the API refuses in a draft', () => {
    smoke(true);
    state.setAnswers('per-day', [{ valueInteger: 201 }]);
    expect(state.errors().get('per-day')).toBe('answer.above_maximum');
    expect(JSON.stringify(state.response())).toContain('201');

    state.setAnswers('per-day', [{ valueInteger: 999_999_999_999 }]);
    expect(state.errors().get('per-day')).toBe('answer.number_too_large');
    expect(JSON.stringify(state.response())).not.toContain('per-day');
  });

  it('reports text that is not a number until the patient corrects it', () => {
    smoke(true);
    state.setUnreadableText('per-day', 'ten');
    expect(state.errors().get('per-day')).toBe('unreadable');
    state.setAnswers('per-day', []);
    expect(state.errors().has('per-day')).toBe(false);
  });

  it('tells when a field shows something that is not sent', () => {
    smoke(true);
    expect(state.hasUnsent()).toBe(false);
    state.setAnswers('per-day', [{ valueInteger: 201 }]);
    expect(state.hasUnsent()).toBe(false);
    state.setAnswers('per-day', [{ valueInteger: 999_999_999_999 }]);
    expect(state.hasUnsent()).toBe(true);
    state.setUnreadableText('per-day', 'ten');
    expect(state.hasUnsent()).toBe(true);
    smoke(false);
    expect(state.hasUnsent()).toBe(false);
  });

  it('blocks a submission when a required question has an unknown type', () => {
    smoke(false);
    expect([...state.errors()]).toEqual([['photo', 'unsupported']]);
  });

  it('shows a missing answer only after the patient tries to continue', () => {
    state.visited('smokes');
    expect(state.visibleError('smokes')).toBeNull();
    expect(state.showErrors(form.item[0] as FormItem)).toBe('smokes');
    expect(state.visibleError('smokes')).toBe('answer.required');
  });

  it('compares a date with the day where the patient is, not with the day in UTC', () => {
    vi.useFakeTimers({ now: new Date(2027, 0, 5, 23, 59) });
    try {
      const url = 'https://example.org/clinic-intake/fhir/not-in-future';
      const born = item('born', 'date', { extension: [{ url, valueBoolean: true }] });
      state = new FormState(formOf([item('s', 'group', { item: [born] })]), []);
      state.setAnswers('born', [{ valueDate: '2027-01-05' }]);
      expect(state.errors().size).toBe(0);
      state.setAnswers('born', [{ valueDate: '2027-01-06' }]);
      expect(state.errors().get('born')).toBe('answer.in_future');
      // The API keeps it in a draft, as it does with other limits.
      expect(state.hasUnsent()).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });
});
