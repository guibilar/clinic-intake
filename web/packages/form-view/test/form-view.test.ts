import { FormDefinition, FormItem } from '@clinic-intake/form-engine';
import { expect, it } from 'vitest';
import {
  answerText,
  autofillOf,
  enabledItems,
  errorsOf,
  errorText,
  flatten,
  isSupported,
  responseOf,
  textOf,
  toAnswer,
} from '../src/index';

const item = (linkId: string, type: string, more: Partial<FormItem> = {}): FormItem => ({
  linkId,
  type: type as FormItem['type'],
  text: linkId,
  ...more,
});

const form: FormDefinition = {
  resourceType: 'Questionnaire',
  url: 'https://example.org/test',
  version: '1',
  title: 'Test',
  status: 'active',
  extension: [],
  item: [
    item('s', 'group', {
      item: [
        item('smokes', 'boolean', { required: true }),
        item('per-day', 'integer', {
          required: true,
          enableWhen: [{ question: 'smokes', operator: '=', answerBoolean: true }],
        }),
        item('photo', 'attachment', { required: true }),
      ],
    }),
  ],
};

it('leaves out the answers of disabled questions, and names what stops a submission', () => {
  const answers = flatten([
    {
      linkId: 's',
      item: [
        { linkId: 'smokes', answer: [{ valueBoolean: false }] },
        { linkId: 'per-day', answer: [{ valueInteger: 5 }] },
      ],
    },
  ]);
  const enabled = enabledItems(form, answers);
  const errors = errorsOf(form, answers, enabled, new Set());

  expect([...enabled]).toEqual(['s', 'smokes', 'photo']);
  expect([...errors]).toEqual([['photo', 'unsupported']]);
  expect(responseOf(form, answers, enabled, errors)).toEqual([
    { linkId: 's', item: [{ linkId: 'smokes', answer: [{ valueBoolean: false }] }] },
  ]);
  expect(isSupported(item('photo', 'attachment'))).toBe(false);
});

it.each([
  ['integer', ' 12 ', { valueInteger: 12 }],
  ['integer', '1.5', null],
  ['integer', 'ten', null],
  ['decimal', '4,50', { valueDecimal: 4.5 }],
  ['decimal', '4.', null],
  ['date', '2020-02-29', { valueDate: '2020-02-29' }],
  ['string', 'a\0b ', { valueString: 'ab ' }],
  ['text', '   ', null],
])('reads %s from "%s"', (type, text, expected) => {
  expect(toAnswer(type, text)).toEqual(expected);
});

it('writes answers and errors as text', () => {
  expect(textOf(undefined)).toBe('');
  expect(textOf({ valueInteger: 0 })).toBe('0');
  expect(answerText(item('b', 'boolean'), [{ valueBoolean: false }])).toBe('No');
  expect(answerText(item('d', 'date'), [{ valueDate: '2020-02-29' }])).toBe('29 February 2020');
  expect(errorText('answer.too_long', item('t', 'text', { maxLength: 5 }))).toBe(
    'Use 5 characters or fewer.',
  );
});

it('tells the browser which question asks for the date of birth, and nothing about the others', () => {
  const url = 'https://example.org/clinic-intake/fhir/autofill';
  const date = { linkId: 'born', type: 'date', text: 'Born?' } as const;
  expect(autofillOf({ ...date, extension: [{ url, valueCode: 'bday' }] })).toBe('bday');
  expect(autofillOf(date)).toBe('off');
});
