import { describe, expect, it } from 'vitest';
import { Answer, evaluate, FormDefinition, ResponseItem } from '../src/index';
import { TODAY } from './contracts';
import { formOf, generate } from './generate';

const forms = generate(7, 200, 10);

/** Checks one fact for every generated form and set of answers. */
function forAll(check: (form: FormDefinition, answers: readonly ResponseItem[]) => void) {
  for (const { item, cases } of forms) {
    for (const { answers } of cases) check(formOf(item), answers);
  }
}

const enabledOf = (form: FormDefinition, answers: readonly ResponseItem[]) =>
  evaluate(form, answers, 'submit', TODAY).enabled;

describe('for every form and set of answers', () => {
  it('a hidden answer changes nothing, so a client can keep it and not send it', () => {
    forAll((form, answers) => {
      const enabled = enabledOf(form, answers);
      const sent = keep(answers, new Set(enabled));
      const result = evaluate(form, sent, 'submit', TODAY);
      expect(result.enabled).toEqual(enabled);
      expect(result.errors.map(({ code }) => code)).not.toContain('answer.disabled');
    });
  });

  it('a draft shows the same questions as a submission, and has no other errors', () => {
    forAll((form, answers) => {
      const draft = evaluate(form, answers, 'draft', TODAY);
      const submit = evaluate(form, answers, 'submit', TODAY);
      expect(draft.enabled).toEqual(submit.enabled);
      expect(submit.errors.filter(({ code }) => code !== 'answer.required')).toEqual(draft.errors);
    });
  });

  it('the order of the answers has no effect', () => {
    forAll((form, answers) => {
      expect(evaluate(form, reverse(answers), 'submit', TODAY)).toEqual(
        evaluate(form, answers, 'submit', TODAY),
      );
    });
  });

  it('the inputs do not change', () => {
    forAll((form, answers) => {
      const before = JSON.stringify([form, answers]);
      evaluate(form, answers, 'submit', TODAY);
      expect(JSON.stringify([form, answers])).toBe(before);
    });
  });
});

it.each([NaN, Infinity, -Infinity])(
  '%d from an empty or wrong input is not an answer',
  (number) => {
    const form = formOf([
      {
        linkId: 's',
        type: 'group',
        text: 'S',
        item: [
          { linkId: 'n', type: 'decimal', text: 'N' },
          {
            linkId: 'more',
            type: 'string',
            text: 'More',
            enableWhen: [{ question: 'n', operator: 'exists', answerBoolean: true }],
          },
        ],
      },
    ]);
    const answer: Answer[] = [{ valueDecimal: number }];
    const result = evaluate(
      form,
      [{ linkId: 's', item: [{ linkId: 'n', answer }] }],
      'draft',
      TODAY,
    );
    expect(result.enabled).toEqual(['s', 'n']);
    expect(result.errors).toHaveLength(1);
  },
);

function keep(items: readonly ResponseItem[], enabled: ReadonlySet<string>): ResponseItem[] {
  return items
    .filter(({ linkId }) => enabled.has(linkId))
    .map((item) => (item.item ? { ...item, item: keep(item.item, enabled) } : item));
}

function reverse(items: readonly ResponseItem[]): ResponseItem[] {
  return items.map((item) => (item.item ? { ...item, item: reverse(item.item) } : item)).reverse();
}
