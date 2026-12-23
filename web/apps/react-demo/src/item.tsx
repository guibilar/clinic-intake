import { FormItem } from '@clinic-intake/form-engine';
import {
  autofillOf,
  errorText,
  isQuestion,
  optionsOf,
  textOf,
  toAnswer,
} from '@clinic-intake/form-view';
import { ReactNode, useEffect } from 'react';
import { SearchQuestion } from './search-question';
import { Form } from './use-form';

export interface ItemProps {
  readonly item: FormItem;
  readonly form: Form;
}

/** Draws one item of a form, and the items in it. The definition decides everything that appears. */
export function Item({ item, form }: ItemProps): ReactNode {
  if (!form.enabled.has(item.linkId)) return null;
  if (item.type === 'group') {
    const id = `group-${item.linkId}`;
    return (
      <section aria-labelledby={id}>
        <h3 id={id}>{item.text}</h3>
        <Items items={item.item} form={form} />
      </section>
    );
  }
  if (item.type === 'display') return <p className="note">{item.text}</p>;
  if (item.type === 'boolean' || item.type === 'choice') {
    return <ChoiceQuestion item={item} form={form} />;
  }
  if (item.type === 'open-choice') return <SearchQuestion item={item} form={form} />;
  if (isQuestion(item)) return <TextQuestion item={item} form={form} />;
  // A newer API can send a type that this client does not know.
  const { id, message } = errorOf(item, form);
  return (
    <div className="note" id={id} tabIndex={-1}>
      <p>
        <strong>{item.text}</strong>
      </p>
      <p>This page cannot show this question. Please tell the clinic your answer.</p>
      {message}
    </div>
  );
}

export function Items({
  items = [],
  form,
}: {
  readonly items: readonly FormItem[] | undefined;
  readonly form: Form;
}) {
  return items.map((item) => <Item key={item.linkId} item={item} form={form} />);
}

/** The attributes that connect a field with its error, and the error itself. */
export function errorOf(item: FormItem, form: Form) {
  const error = form.showsErrors ? form.errors.get(item.linkId) : undefined;
  const id = `question-${item.linkId}`;
  return {
    id,
    invalid: error !== undefined,
    describedBy: error ? `${id}-error` : undefined,
    message: error && (
      <p className="error" id={`${id}-error`}>
        {errorText(error, item)}
      </p>
    ),
  };
}

export function Optional({ item }: { readonly item: FormItem }) {
  return item.required ? null : <span className="muted"> (optional)</span>;
}

function TextQuestion({ item, form }: ItemProps) {
  const { linkId, type } = item;
  const { id, invalid, describedBy, message } = errorOf(item, form);
  // A browser does not give the text of an incomplete date, so the field is empty when the question comes back.
  useEffect(() => {
    if (form.unreadableText(linkId) === '') form.setAnswers(linkId, []);
    // Only when the field appears.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const read = (field: HTMLInputElement | HTMLTextAreaElement) => {
    const answer = toAnswer(type, field.value);
    if (answer) form.setAnswers(linkId, [answer]);
    // A date field with only a day has the value "", and only this property tells.
    else if (field.value.trim() !== '' || field.validity.badInput)
      form.setUnreadable(linkId, field.value);
    else form.setAnswers(linkId, []);
  };
  const field = {
    id,
    // The browser keeps the text as typed: "4,50" does not become "4.5".
    defaultValue: form.unreadableText(linkId) ?? textOf(form.answersOf(linkId)[0]),
    'aria-required': item.required,
    'aria-invalid': invalid,
    'aria-describedby': describedBy,
  };
  return (
    <div className="question">
      <label className="label" htmlFor={id}>
        {item.text}
        <Optional item={item} />
      </label>
      {message}
      {type === 'text' ? (
        <textarea
          {...field}
          rows={4}
          onChange={(event) => {
            read(event.target);
          }}
        />
      ) : (
        <input
          {...field}
          autoComplete={autofillOf(item)}
          type={type === 'date' ? 'date' : 'text'}
          inputMode={type === 'integer' ? 'numeric' : type === 'decimal' ? 'decimal' : undefined}
          onChange={(event) => {
            read(event.target);
          }}
          // Browsers send no change event for a part of a date.
          onBlur={(event) => {
            if (type === 'date') read(event.target);
          }}
        />
      )}
    </div>
  );
}

function ChoiceQuestion({ item, form }: ItemProps) {
  const { id, invalid, describedBy, message } = errorOf(item, form);
  const answers = form.answersOf(item.linkId);
  const options = optionsOf(item);
  const chosen = new Set(
    options
      .filter((option) => answers.some((given) => option.matches(given)))
      .map(({ key }) => key),
  );
  const choose = (key: string) => {
    const next = new Set(item.repeats ? chosen : []);
    if (chosen.has(key)) next.delete(key);
    else next.add(key);
    form.setAnswers(
      item.linkId,
      options.filter((option) => next.has(option.key)).map(({ answer }) => answer),
    );
  };
  const group = item.repeats
    ? {}
    : { role: 'radiogroup', 'aria-required': item.required, 'aria-invalid': invalid };
  return (
    <fieldset className="question" id={id} tabIndex={-1} aria-describedby={describedBy} {...group}>
      <legend className="label">
        {item.text}
        <Optional item={item} />
        {item.repeats && <span className="muted"> Choose all that apply.</span>}
      </legend>
      {message}
      {options.map(({ key, label }) => (
        <label className="option" key={key}>
          <input
            type={item.repeats ? 'checkbox' : 'radio'}
            name={id}
            checked={chosen.has(key)}
            onChange={() => {
              choose(key);
            }}
          />
          {label}
        </label>
      ))}
      {!item.repeats && !item.required && chosen.size > 0 && (
        <button
          type="button"
          className="secondary"
          onClick={() => {
            form.setAnswers(item.linkId, []);
            document.getElementById(id)?.focus();
          }}
        >
          Clear<span className="visually-hidden"> the answer to {item.text}</span>
        </button>
      )}
    </fieldset>
  );
}
