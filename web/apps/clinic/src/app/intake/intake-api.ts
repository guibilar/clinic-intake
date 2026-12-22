import { HttpClient, HttpHeaders, HttpResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  AnswersRequest,
  FormSummary,
  IntakeResponse,
  StartRequest,
} from '@clinic-intake/api-client';
import { FormDefinition } from '@clinic-intake/form-engine';
import { firstValueFrom, map, Observable } from 'rxjs';

/** A response with its revision, which the next change must name. */
export interface Revised {
  readonly response: IntakeResponse;
  readonly revision: string;
}

/** Browsers refuse a larger request that must survive the page. */
const MAX_KEEPALIVE_LENGTH = 20_000;

/** A lost connection can leave a request without any reply. Then it counts as failed, and the page can try again. */
const timeout = 15_000;

@Injectable({ providedIn: 'root' })
export class IntakeApi {
  private readonly http = inject(HttpClient);

  forms(): Promise<readonly FormSummary[]> {
    return firstValueFrom(this.http.get<readonly FormSummary[]>('/api/forms', { timeout }));
  }

  definition(versionId: string): Promise<FormDefinition> {
    return firstValueFrom(
      this.http.get<FormDefinition>(`/api/form-versions/${versionId}`, { timeout }),
    );
  }

  start(formId: string): Promise<void> {
    const body: StartRequest = { formId };
    return firstValueFrom(
      this.http.post<unknown>('/api/responses', body, { timeout }).pipe(map(() => undefined)),
    );
  }

  /** Null when this browser has no session. */
  current(): Promise<Revised | null> {
    return firstValueFrom(
      this.http
        .get<IntakeResponse>('/api/responses/current', { observe: 'response', timeout })
        .pipe(map((reply) => (reply.body ? revised(reply, reply.body) : null))),
    );
  }

  /** Returns the new revision. The save finishes even when the patient closes the page. */
  save(body: AnswersRequest, revision: string): Promise<string> {
    return firstValueFrom(
      this.http
        .put('/api/responses/current/answers', body, {
          headers: ifMatch(revision),
          observe: 'response',
          timeout,
          keepalive: JSON.stringify(body).length < MAX_KEEPALIVE_LENGTH,
        })
        .pipe(map(revisionOf)),
    );
  }

  submit(revision: string): Promise<Revised> {
    const reply: Observable<HttpResponse<IntakeResponse>> = this.http.post<IntakeResponse>(
      '/api/responses/current/submit',
      null,
      { headers: ifMatch(revision), observe: 'response', timeout },
    );
    return firstValueFrom(reply.pipe(map((r) => revised(r, r.body as IntakeResponse))));
  }
}

function ifMatch(revision: string): HttpHeaders {
  return new HttpHeaders({ 'If-Match': revision });
}

function revisionOf(reply: HttpResponse<unknown>): string {
  return reply.headers.get('ETag') ?? '';
}

function revised(reply: HttpResponse<unknown>, response: IntakeResponse): Revised {
  return { response, revision: revisionOf(reply) };
}
