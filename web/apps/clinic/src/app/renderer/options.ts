import { Answer, FormItem } from '@clinic-intake/form-engine';
import { formatDate } from './error-text';

export interface Option {
  readonly key: string;
  readonly label: string;
  readonly answer: Answer;
  matches(answer: Answer): boolean;
}

export function optionsOf(item: FormItem): Option[] {
  if (item.type === 'boolean') {
    return [true, false].map((value) => ({
      key: String(value),
      label: value ? 'Yes' : 'No',
      answer: { valueBoolean: value },
      matches: (answer) => answer.valueBoolean === value,
    }));
  }
  return (item.answerOption ?? []).map(({ valueCoding: coding }) => ({
    key: `${coding.system ?? ''}|${coding.code}`,
    label: coding.display ?? coding.code,
    // The code decides. The label belongs to the form version, so it is not part of the answer.
    answer: {
      valueCoding: { ...(coding.system ? { system: coding.system } : {}), code: coding.code },
    },
    matches: ({ valueCoding: given }) =>
      given?.code === coding.code && (given.system ?? '') === (coding.system ?? ''),
  }));
}

/**
 * The answers as text, for the review page.
 *
 * @param uncoded What to write after a medication that the patient typed. It has no code, so another system can
 * misunderstand it.
 */
export function answerText(item: FormItem, answers: readonly Answer[], uncoded = ''): string {
  if (item.type === 'open-choice') {
    return answers
      .map(({ valueCoding: coding, valueString: text = '' }) =>
        coding ? (coding.display ?? coding.code) : text + uncoded,
      )
      .join('\n');
  }
  if (item.type === 'boolean' || item.type === 'choice') {
    return optionsOf(item)
      .filter((option) => answers.some((answer) => option.matches(answer)))
      .map((option) => option.label)
      .join(', ');
  }
  return answers
    .map((answer) =>
      answer.valueDate
        ? formatDate(answer.valueDate)
        : String(answer.valueString ?? answer.valueInteger ?? answer.valueDecimal ?? ''),
    )
    .join(', ');
}
