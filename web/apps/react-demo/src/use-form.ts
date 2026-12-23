import { Answer, FormDefinition, ResponseItem } from '@clinic-intake/form-engine';
import {
  Answers,
  enabledItems,
  errorsOf,
  flatten,
  QuestionError,
  responseOf,
} from '@clinic-intake/form-view';
import { useState } from 'react';

export interface Form {
  readonly enabled: ReadonlySet<string>;
  /** All errors that stop a submission, in form order. */
  readonly errors: ReadonlyMap<string, QuestionError>;
  readonly response: readonly ResponseItem[];
  /** The page shows errors only after the first try to send. */
  readonly showsErrors: boolean;
  /** The page has something that the API does not have. */
  readonly isChanged: boolean;
  showErrors(): void;
  answersOf(linkId: string): readonly Answer[];
  setAnswers(linkId: string, answers: readonly Answer[]): void;
  unreadableText(linkId: string): string | undefined;
  /** Text without a value, such as "ten" for a number. */
  setUnreadable(linkId: string, text: string): void;
}

interface Given {
  readonly answers: Answers;
  readonly unreadable: ReadonlyMap<string, string>;
}

/** The answers of one form, and everything that follows from them. The rules come from the shared engine. */
export function useForm(definition: FormDefinition, saved: readonly ResponseItem[]): Form {
  const [{ answers, unreadable }, setGiven] = useState<Given>(() => ({
    answers: flatten(saved),
    unreadable: new Map(),
  }));
  const [showsErrors, setShowsErrors] = useState(false);
  const [isChanged, setIsChanged] = useState(false);
  const enabled = enabledItems(definition, answers);
  const errors = errorsOf(definition, answers, enabled, unreadable);

  const change = (linkId: string, given: readonly Answer[], text?: string) => {
    setIsChanged(true);
    setGiven((before) => {
      const texts = new Map(before.unreadable);
      if (text === undefined) texts.delete(linkId);
      else texts.set(linkId, text);
      return { answers: new Map(before.answers).set(linkId, given), unreadable: texts };
    });
  };

  return {
    enabled,
    errors,
    response: responseOf(definition, answers, enabled, errors),
    showsErrors,
    isChanged,
    showErrors: () => {
      setShowsErrors(true);
    },
    answersOf: (linkId) => answers.get(linkId) ?? [],
    setAnswers: (linkId, given) => {
      change(linkId, given);
    },
    unreadableText: (linkId) => unreadable.get(linkId),
    setUnreadable: (linkId, text) => {
      change(linkId, [], text);
    },
  };
}
