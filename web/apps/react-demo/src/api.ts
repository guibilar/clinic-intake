import {
  AnswersRequest,
  FormSummary,
  IntakeResponse,
  LookupResults,
  Problem,
} from '@clinic-intake/api-client';
import { FormDefinition, ResponseItem } from '@clinic-intake/form-engine';
import { answersKey } from '@clinic-intake/form-view';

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
    readonly code = '',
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
  const traceId = problem?.traceId;
  throw new ApiError(reply.status, traceId ?? null, problem?.code ?? '');
}

const json = (body: object): RequestInit => ({
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(body),
});

/** In the public demo, each visitor has a clinic of their own. */
export async function startDemo(): Promise<void> {
  await send('/api/demo/workspace', { method: 'POST', signal: AbortSignal.timeout(2 * TIMEOUT) });
  // Otherwise the next page asks for the start again, without a reason.
  if ((await send('/api/workspace')).status === 204) throw new ApiError(0, null, 'no_cookies');
}

export async function readForms(): Promise<readonly FormSummary[]> {
  return (await send('/api/forms')).json() as Promise<readonly FormSummary[]>;
}

interface Current {
  readonly response: IntakeResponse;
  readonly revision: string;
}

/** Null when this browser has no open form. */
async function readCurrent(): Promise<Current | null> {
  const reply = await send('/api/responses/current');
  if (reply.status === 204) return null;
  return {
    response: (await reply.json()) as IntakeResponse,
    revision: reply.headers.get('ETag') ?? '',
  };
}

/** Null when this browser has no form that it can still change. */
export async function readOpenForm(): Promise<OpenForm | null> {
  const current = await readCurrent();
  if (current === null || current.response.submittedAt) return null;
  const definition = await send(`/api/form-versions/${current.response.formVersionId}`);
  return { ...current, definition: (await definition.json()) as FormDefinition };
}

export async function startForm(formId: string): Promise<OpenForm | null> {
  await send('/api/responses', { method: 'POST', ...json({ formId }) });
  return readOpenForm();
}

/** Another response, or other answers, took the place of the ones in this page. */
const REPLACED = 412;
const CLOSED = 401;

/**
 * Saves the answers of one open form and submits them. A reply can get lost after the API did its work, so a second try
 * first finds out what the API already has.
 */
export class Sender {
  private revision: string;
  /** Everything that this page sent. The reply to each one can get lost. */
  private readonly sent = new Set<string>();

  constructor(private readonly open: OpenForm) {
    this.revision = open.revision;
  }

  async send(answers: readonly ResponseItem[]): Promise<void> {
    this.sent.add(answersKey(answers));
    try {
      await this.saveAndSubmit(answers);
    } catch (error) {
      if (!(error instanceof ApiError) || ![409, 412].includes(error.status)) throw error;
      const current = await readCurrent();
      if (current === null) throw new ApiError(CLOSED, null);
      if (current.response.id !== this.open.response.id) throw new ApiError(REPLACED, null);
      // Only when the API has the answers of this page, so that nothing from another window gets lost.
      if (!this.sent.has(answersKey(current.response.answers))) throw new ApiError(REPLACED, null);
      if (current.response.submittedAt) return;
      this.revision = current.revision;
      await this.saveAndSubmit(answers);
    }
  }

  private async saveAndSubmit(answers: readonly ResponseItem[]): Promise<void> {
    const request: AnswersRequest = { answers: [...answers] };
    const { headers, ...body } = json(request);
    const saved = await send('/api/responses/current/answers', {
      method: 'PUT',
      headers: { ...headers, 'If-Match': this.revision },
      ...body,
    });
    this.revision = saved.headers.get('ETag') ?? '';
    await send('/api/responses/current/submit', {
      method: 'POST',
      headers: { 'If-Match': this.revision },
    });
  }
}

export async function findMedications(q: string, signal: AbortSignal): Promise<LookupResults> {
  const query = new URLSearchParams({ q }).toString();
  return (
    await send(`/api/lookups/medications?${query}`, { signal })
  ).json() as Promise<LookupResults>;
}
