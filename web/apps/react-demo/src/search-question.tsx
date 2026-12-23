import { LookupResult } from '@clinic-intake/api-client';
import { Answer } from '@clinic-intake/form-engine';
import { answerText } from '@clinic-intake/form-view';
import { useEffect, useRef, useState } from 'react';
import { findMedications } from './api';
import { errorOf, ItemProps, Optional } from './item';

const MIN_LENGTH = 3;
const MAX_LENGTH = 80;
const PAUSE = 300;
/** The API answers in less than two seconds. After this time, the connection is the problem. */
const LIMIT = 4000;

interface Found {
  readonly query: string;
  /** Null when the search does not work now. */
  readonly results: readonly LookupResult[] | null;
}

/** A question with a search in another system. The typed text always counts, so the patient never has to wait for it. */
export function SearchQuestion({ item, form }: ItemProps) {
  const { id, invalid, describedBy, message } = errorOf(item, form);
  const saved = form.answersOf(item.linkId);
  const [chosen, setChosen] = useState<readonly Answer[]>(() =>
    item.repeats ? saved : saved.filter((answer) => answer.valueCoding),
  );
  const [text, setText] = useState(() => (item.repeats ? '' : (saved[0]?.valueString ?? '')));
  const [found, setFound] = useState<Found | null>(null);
  const field = useRef<HTMLInputElement>(null);
  const [changes, setChanges] = useState(0);
  const [done, setDone] = useState('');
  // Not in the middle of a character that has two parts.
  const query = text
    .trim()
    .slice(0, MAX_LENGTH)
    .replace(/[\uD800-\uDBFF]$/, '');
  const hasField = item.repeats === true || chosen.length === 0;

  useEffect(() => {
    if (query.length < MIN_LENGTH) return;
    const stop = new AbortController();
    let isOver = false;
    const end = (results: Found['results']) => {
      if (!isOver) setFound({ query, results });
      isOver = true;
    };
    const pause = setTimeout(() => {
      findMedications(query, stop.signal).then(
        ({ available, results }) => {
          end(available ? results : null);
        },
        () => {
          end(null);
        },
      );
    }, PAUSE);
    const limit = setTimeout(() => {
      end(null);
    }, PAUSE + LIMIT);
    return () => {
      isOver = true;
      clearTimeout(pause);
      clearTimeout(limit);
      stop.abort();
    };
  }, [query]);

  // The pressed button disappears, and the focus must not disappear with it.
  useEffect(() => {
    if (changes > 0) (field.current ?? document.getElementById(`${id}-remove`))?.focus();
  }, [changes, id]);

  const change = (next: readonly Answer[], typed: string, news = '') => {
    setDone(news);
    setChosen(next);
    setText(typed);
    const valueString = typed.trim();
    const isNew = valueString !== '' && !next.some((other) => other.valueString === valueString);
    form.setAnswers(item.linkId, isNew ? [...next, { valueString }] : next);
  };
  const add = (answer: Answer, name: string) => {
    const isKnown = chosen.some((other) =>
      answer.valueCoding
        ? other.valueCoding?.code === answer.valueCoding.code
        : other.valueString === answer.valueString,
    );
    change(isKnown ? chosen : [...chosen, answer], '', `Added ${name}.`);
    setChanges(changes + 1);
  };

  const current = found?.query === query && query.length >= MIN_LENGTH ? found : null;
  const results = current?.results?.filter(
    ({ code }) => !chosen.some((answer) => answer.valueCoding?.code === code),
  );
  return (
    <div className="question">
      <label className="label" htmlFor={id}>
        {item.text}
        <Optional item={item} />
      </label>
      {message}
      {chosen.length > 0 && (
        <ul aria-label={`Your answers to: ${item.text}`}>
          {chosen.map((answer, index) => {
            const name = answerText(item, [answer]);
            return (
              <li className="chosen" key={`${answer.valueCoding?.code ?? ''} ${name}`}>
                <span>{name}</span>
                <button
                  type="button"
                  className="secondary"
                  id={index === 0 ? `${id}-remove` : undefined}
                  onClick={() => {
                    change(
                      chosen.filter((other) => other !== answer),
                      text,
                      `Removed ${name}.`,
                    );
                    setChanges(changes + 1);
                  }}
                >
                  Remove<span className="visually-hidden"> {name}</span>
                </button>
              </li>
            );
          })}
        </ul>
      )}
      {hasField && (
        <>
          <p className="muted" id={`${id}-hint`}>
            {item.repeats && 'Add one after the other. '}Type the whole name to search. A public
            service gets this text, but not who you are.
          </p>
          <input
            id={id}
            ref={field}
            type="text"
            autoComplete="off"
            autoCapitalize="none"
            spellCheck={false}
            value={text}
            aria-required={(item.required && chosen.length === 0) || undefined}
            aria-invalid={invalid}
            aria-describedby={[describedBy, `${id}-hint`].filter(Boolean).join(' ')}
            onChange={(event) => {
              change(chosen, event.target.value.replaceAll('\0', ''));
            }}
            onKeyDown={(event) => {
              if (event.key !== 'Enter' || event.nativeEvent.isComposing || text.trim() === '')
                return;
              if (item.repeats) {
                event.preventDefault();
                add({ valueString: text.trim() }, text.trim());
              }
            }}
          />
        </>
      )}
      <p className="muted" role="status">
        {done || (current && statusOf(results))}
      </p>
      {results && results.length > 0 && (
        <ul aria-label="Search results">
          {results.map(({ system, code, display }) => (
            <li key={code}>
              <button
                type="button"
                className="option"
                onClick={() => {
                  add({ valueCoding: { system, code, display } }, display);
                }}
              >
                {display}
              </button>
            </li>
          ))}
        </ul>
      )}
      {item.repeats && text.trim() !== '' && (
        <button
          type="button"
          className="secondary"
          onClick={() => {
            add({ valueString: text.trim() }, text.trim());
          }}
        >
          Add “{text.trim()}” as typed
        </button>
      )}
    </div>
  );
}

function statusOf(results: readonly LookupResult[] | undefined): string {
  if (!results) return 'The search is unavailable. Type the name instead.';
  if (results.length === 0) {
    return 'No result yet. Type the whole name, or use it as you typed it.';
  }
  return results.length === 1 ? '1 result' : `${String(results.length)} results`;
}
