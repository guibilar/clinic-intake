import {
  AnswersRequest,
  FormSummary,
  IntakeResponse,
  LookupResults,
  Problem,
} from '@clinic-intake/api-client';
import { FormDefinition } from '@clinic-intake/form-engine';

/** The open response of this browser, and the revision that the next change must name. */
export interface OpenForm {
  readonly response: IntakeResponse;
  readonly definition: FormDefinition;
  readonly revision: string;
}

export class ApiError extends Error {
  constructor(
    /** 0 when no answer came. */
    readonly status: number,
    readonly traceId: string | null,
  ) {
    super(`The API answered ${String(status)}`);
  }
}

const TIMEOUT = 15_000;

async function send(path: string, init: RequestInit = {}): Promise<Response> {
  let reply: Response;
  try {
    reply = await fetch(path, { signal: AbortSignal.timeout(TIMEOUT), ...init });
  } catch {
    throw new ApiError(0, null);
  }
  if (reply.ok) return reply;
  const problem = (await reply.json().catch(() => null)) as Problem | null;
  const traceId = problem?.['traceId'];
  throw new ApiError(reply.status, typeof traceId === 'string' ? traceId : null);
}

const json = (body: object): RequestInit => ({
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(body),
});

export async function readForms(): Promise<readonly FormSummary[]> {
  return (await send('/api/forms')).json() as Promise<readonly FormSummary[]>;
}

/** Null when this browser has no open form. */
export async function readOpenForm(): Promise<OpenForm | null> {
  const reply = await send('/api/responses/current');
  return reply.status === 204 ? null : withDefinition(reply);
}

export async function startForm(formId: string): Promise<OpenForm | null> {
  await send('/api/responses', { method: 'POST', ...json({ formId }) });
  return readOpenForm();
}

/** Returns the new revision. */
export async function saveAnswers(answers: AnswersRequest, revision: string): Promise<string> {
  const { headers, ...body } = json(answers);
  const reply = await send('/api/responses/current/answers', {
    method: 'PUT',
    headers: { ...headers, 'If-Match': revision },
    ...body,
  });
  return reply.headers.get('ETag') ?? '';
}

export async function submitAnswers(revision: string): Promise<void> {
  await send('/api/responses/current/submit', {
    method: 'POST',
    headers: { 'If-Match': revision },
  });
}

export async function findMedications(q: string, signal: AbortSignal): Promise<LookupResults> {
  const query = new URLSearchParams({ q }).toString();
  return (
    await send(`/api/lookups/medications?${query}`, { signal })
  ).json() as Promise<LookupResults>;
}

async function withDefinition(reply: Response): Promise<OpenForm> {
  const response = (await reply.json()) as IntakeResponse;
  const definition = await send(`/api/form-versions/${response.formVersionId}`);
  return {
    response,
    definition: (await definition.json()) as FormDefinition,
    revision: reply.headers.get('ETag') ?? '',
  };
}
