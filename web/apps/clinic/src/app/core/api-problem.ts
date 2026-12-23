import { HttpErrorResponse } from '@angular/common/http';
import { DefinitionError } from '@clinic-intake/api-client';

/** What a page can show about a failed request. */
export interface ApiProblem {
  /** True when no answer came from the API, for example with no network. */
  readonly unreachable: boolean;
  /** Finds the log and trace on the server. Null when the API gave none. */
  readonly traceId: string | null;
  /** The stable code of the API, or an empty text. */
  readonly code: string;
}

export function toApiProblem(error: unknown): ApiProblem {
  const response = error instanceof HttpErrorResponse ? error : null;
  const body: unknown = response?.error;
  const traceId =
    typeof body === 'object' &&
    body !== null &&
    'traceId' in body &&
    typeof body.traceId === 'string'
      ? body.traceId
      : null;
  return {
    unreachable:
      traceId === null && (response === null || response.status === 0 || response.status >= 502),
    traceId,
    code: problemOf(error).code,
  };
}

/** The stable code and the errors of a problem from the API. */
export function problemOf(error: unknown): {
  readonly status: number;
  readonly code: string;
  readonly errors: readonly (DefinitionError & { readonly formId?: string })[];
} {
  const response = error instanceof HttpErrorResponse ? error : null;
  const body = response?.error as { code?: unknown; errors?: unknown } | null | undefined;
  return {
    status: response?.status ?? 0,
    code: typeof body?.code === 'string' ? body.code : '',
    errors: Array.isArray(body?.errors) ? (body.errors as DefinitionError[]) : [],
  };
}
