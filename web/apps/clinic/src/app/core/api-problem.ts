import { HttpErrorResponse } from '@angular/common/http';

/** What a page can show about a failed request. */
export interface ApiProblem {
  /** True when no answer came from the API, for example with no network. */
  readonly unreachable: boolean;
  /** Finds the log and trace on the server. Null when the API gave none. */
  readonly traceId: string | null;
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
  };
}
