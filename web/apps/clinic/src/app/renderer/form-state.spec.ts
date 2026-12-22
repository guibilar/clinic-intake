import { FormDefinition, FormItem } from '@clinic-intake/form-engine';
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

describe('FormState', () => {
  let state: FormState;
  beforeEach(() => (state = new FormState(form, [])));

  const smoke = (value: boolean) => {
    state.setAnswers('smokes', [{ valueBoolean: value }]);
  };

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
});
