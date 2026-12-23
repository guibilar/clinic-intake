import { FormSummary } from '@clinic-intake/api-client';
import { LIMITS, SEARCH_NOTICE } from '@clinic-intake/form-view';
import { KeyboardEvent, useEffect, useRef, useState } from 'react';
import { ApiError, OpenForm, readForms, readOpenForm, Sender, startDemo, startForm } from './api';
import { Items } from './item';
import { useForm } from './use-form';

type View =
  | { readonly kind: 'loading' }
  | { readonly kind: 'start' }
  | { readonly kind: 'forms'; readonly forms: readonly FormSummary[] }
  | { readonly kind: 'form'; readonly open: OpenForm }
  | { readonly kind: 'sent'; readonly title: string };

async function firstView(): Promise<View> {
  const open = await readOpenForm();
  return open ? { kind: 'form', open } : formsView();
}

/** A visitor of the public demo first needs a clinic. It can also end while the page is open. */
function orStart(error: unknown): View {
  if (error instanceof ApiError && error.code === 'no_workspace') return { kind: 'start' };
  throw error;
}

async function formsView(): Promise<View> {
  return { kind: 'forms', forms: await readForms() };
}

/**
 * A second client, to show that the contract does not depend on Angular. It has the whole form on one page and saves
 * only when the patient sends it. The main client does more: steps, automatic saves, and a review.
 */
export function App() {
  const [view, setView] = useState<View>({ kind: 'loading' });
  const [error, setError] = useState<unknown>(null);

  const loading = useRef(false);

  const show = (load: () => Promise<View>) => {
    // A double click must not start two forms.
    if (loading.current) return;
    loading.current = true;
    setError(null);
    load()
      .catch(orStart)
      .then(setView, setError)
      .finally(() => {
        loading.current = false;
      });
  };
  useEffect(() => {
    firstView().catch(orStart).then(setView, setError);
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
        {view.kind === 'start' && (
          <>
            <Title text="Clinic Intake in React" />
            <p>
              You get a clinic of your own. After 24 hours, it is deleted with everything in it.
            </p>
            <button
              type="button"
              onClick={() => {
                show(async () => {
                  await startDemo();
                  return firstView();
                });
              }}
            >
              Start the demo
            </button>
          </>
        )}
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
              {view.forms.length === 0 && (
                <li>There are no forms now. Please contact the clinic.</li>
              )}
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
            onReload={() => {
              show(firstView);
            }}
            onLeave={() => {
              show(formsView);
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
  const { status, traceId, code } = error instanceof ApiError ? error : new ApiError(0, null);
  return (
    <div role="alert" className="note">
      <p>{LIMITS[code] ?? MESSAGES[status] ?? 'Something went wrong. Please try again.'}</p>
      {traceId && !LIMITS[code] && <p>Error ID: {traceId}</p>}
    </div>
  );
}

const UNREACHABLE = 'We could not reach the clinic. Check your connection and try again.';
const REPLACED = 'This form changed in another window.';
const MESSAGES: Partial<Record<number, string>> = {
  0: UNREACHABLE,
  401: 'Your form is closed. For your privacy, that happens 24 hours after its start.',
  409: REPLACED,
  412: REPLACED,
  422: 'The clinic could not accept an answer. Please check your answers.',
  502: UNREACHABLE,
  503: UNREACHABLE,
  504: UNREACHABLE,
};

interface FormPageProps {
  readonly open: OpenForm;
  readonly onSent: () => void;
  readonly onReload: () => void;
  readonly onLeave: () => void;
}

function FormPage({ open, onSent, onReload, onLeave }: FormPageProps) {
  const { definition, response } = open;
  const [sender] = useState(() => new Sender(open));
  const form = useForm(definition, response.answers);
  const [sending, setSending] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const status = error instanceof ApiError ? error.status : 0;

  // This client saves only at the end, so the browser asks before the page and its answers disappear.
  const { isChanged } = form;
  useEffect(() => {
    if (!isChanged) return;
    const ask = (event: BeforeUnloadEvent) => {
      event.preventDefault();
    };
    window.addEventListener('beforeunload', ask);
    return () => {
      window.removeEventListener('beforeunload', ask);
    };
  }, [isChanged]);

  const send = async () => {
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
      await sender.send(form.response);
      onSent();
    } catch (failure) {
      setError(failure);
      setSending(false);
    }
  };

  return (
    <>
      <Title text={definition.title} />
      <form
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
        }}
        onKeyDown={stopEnter}
      >
        {/* A change during the last request would not reach the clinic. */}
        <div inert={sending}>
          {definition.item
            .filter(({ linkId }) => form.enabled.has(linkId))
            .map((section) => (
              <section key={section.linkId} aria-labelledby={`group-${section.linkId}`}>
                <h2 id={`group-${section.linkId}`}>{section.text}</h2>
                <Items items={section.item} form={form} />
              </section>
            ))}
        </div>
        <p role="status">{sending && 'Sending…'}</p>
        {error !== null && <Problem error={error} />}
        <div className="actions">
          {status === 401 ? (
            <button type="button" onClick={onLeave}>
              See the forms
            </button>
          ) : status === 409 || status === 412 ? (
            <button type="button" onClick={onReload}>
              Load it again
            </button>
          ) : (
            <button type="button" aria-disabled={sending} onClick={() => void send()}>
              Send to the clinic
            </button>
          )}
          <button
            type="button"
            className="secondary"
            onClick={() => {
              if (!isChanged || confirm('Your answers on this page are not saved. Leave it?')) {
                onLeave();
              }
            }}
          >
            Choose another form
          </button>
        </div>
      </form>
    </>
  );
}

/** The form is one page without a review, so the Enter key in a field must not send it. */
function stopEnter(event: KeyboardEvent): void {
  if (event.key === 'Enter' && event.target instanceof HTMLInputElement) event.preventDefault();
}
