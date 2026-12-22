import { FormSummary } from '@clinic-intake/api-client';
import { SEARCH_NOTICE } from '@clinic-intake/form-view';
import { FormEvent, useEffect, useRef, useState } from 'react';
import {
  ApiError,
  OpenForm,
  readForms,
  readOpenForm,
  saveAnswers,
  startForm,
  submitAnswers,
} from './api';
import { Items } from './item';
import { useForm } from './use-form';

type View =
  | { readonly kind: 'loading' }
  | { readonly kind: 'forms'; readonly forms: readonly FormSummary[] }
  | { readonly kind: 'form'; readonly open: OpenForm }
  | { readonly kind: 'sent'; readonly title: string };

async function firstView(): Promise<View> {
  const open = await readOpenForm();
  return open && !open.response.submittedAt
    ? { kind: 'form', open }
    : { kind: 'forms', forms: await readForms() };
}

/**
 * A second client, to show that the contract does not depend on Angular. It has the whole form on one page and saves
 * only when the patient sends it. The main client does more: steps, automatic saves, and a review.
 */
export function App() {
  const [view, setView] = useState<View>({ kind: 'loading' });
  const [error, setError] = useState<unknown>(null);

  const show = (load: () => Promise<View>) => {
    setError(null);
    load().then(setView, setError);
  };
  useEffect(() => {
    firstView().then(setView, setError);
  }, []);

  return (
    <>
      <header>
        <p className="demo-notice">
          <strong>Demo.</strong> Use invented information only. Do not enter real health data.
        </p>
        <nav>
          <strong>Clinic Intake in React</strong>
          <a href="/">Main client</a>
        </nav>
      </header>
      <main>
        {view.kind === 'loading' && !error && <p role="status">Loading…</p>}
        {view.kind === 'forms' && (
          <>
            <Title text="Which visit do you have?" />
            <p>
              This page shows the same forms as the main client, from the same definitions and with
              the same rules.
            </p>
            <ul>
              {view.forms.map(({ id, title }) => (
                <li key={id}>
                  <button
                    type="button"
                    onClick={() => {
                      show(async () => {
                        const open = await startForm(id);
                        return open ? { kind: 'form', open } : firstView();
                      });
                    }}
                  >
                    {title}
                  </button>
                </li>
              ))}
            </ul>
            <p className="source">{SEARCH_NOTICE}</p>
          </>
        )}
        {view.kind === 'form' && (
          <FormPage
            key={view.open.response.id}
            open={view.open}
            onSent={() => {
              setView({ kind: 'sent', title: view.open.definition.title });
            }}
          />
        )}
        {view.kind === 'sent' && (
          <>
            <Title text="Thank you. The clinic has your answers." />
            <p>{view.title}</p>
            <button
              type="button"
              onClick={() => {
                show(firstView);
              }}
            >
              Back to the start
            </button>
          </>
        )}
        {error !== null && (
          <>
            <Problem error={error} />
            <button
              type="button"
              onClick={() => {
                show(firstView);
              }}
            >
              Try again
            </button>
          </>
        )}
      </main>
    </>
  );
}

/** Takes the focus, so that a screen reader reads the new page. */
function Title({ text }: { readonly text: string }) {
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
    document.title = `${text} – Clinic Intake in React (demo)`;
  }, [text]);
  return (
    <h1 ref={heading} tabIndex={-1}>
      {text}
    </h1>
  );
}

function Problem({ error }: { readonly error: unknown }) {
  const { status, traceId } = error instanceof ApiError ? error : new ApiError(0, null);
  return (
    <div role="alert" className="note">
      <p>
        {status === 401
          ? 'Your form is closed. Please start again.'
          : status === 409 || status === 412
            ? 'This form changed in another window. Load this page again.'
            : status === 0
              ? 'The connection does not work. Your answers are still in this page.'
              : 'Something went wrong on our side.'}
      </p>
      {traceId && <p>Error ID: {traceId}</p>}
    </div>
  );
}

function FormPage({ open, onSent }: { readonly open: OpenForm; onSent: () => void }) {
  const { definition, response } = open;
  // Each save gives a new one, and a second try after a failure needs it.
  const revision = useRef(open.revision);
  const form = useForm(definition, response.answers);
  const [sending, setSending] = useState(false);
  const [error, setError] = useState<unknown>(null);

  const send = async (event: FormEvent) => {
    event.preventDefault();
    if (sending) return;
    setError(null);
    form.showErrors();
    const [wrong] = form.errors.keys();
    if (wrong) {
      document.getElementById(`question-${wrong}`)?.focus();
      return;
    }
    setSending(true);
    try {
      revision.current = await saveAnswers({ answers: [...form.response] }, revision.current);
      await submitAnswers(revision.current);
      onSent();
    } catch (failure) {
      setError(failure);
      setSending(false);
    }
  };

  return (
    <>
      <Title text={definition.title} />
      <form noValidate onSubmit={(event) => void send(event)}>
        {definition.item
          .filter(({ linkId }) => form.enabled.has(linkId))
          .map((section) => (
            <section key={section.linkId} aria-labelledby={`group-${section.linkId}`}>
              <h2 id={`group-${section.linkId}`}>{section.text}</h2>
              <Items items={section.item} form={form} />
            </section>
          ))}
        {error !== null && <Problem error={error} />}
        <button type="submit" aria-disabled={sending}>
          Send to the clinic
        </button>
      </form>
    </>
  );
}
