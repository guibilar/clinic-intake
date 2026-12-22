import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  AdminForm,
  AdminSection,
  DefinitionError,
  DependentForm,
  DraftContent,
  FormVersion,
  PublishedVersion,
  SectionVersion,
  Staff,
} from '@clinic-intake/api-client';
import { firstValueFrom, map, Observable } from 'rxjs';

/** Forms and shared sections have the same endpoints for drafts and versions. */
export type Kind = 'forms' | 'sections';

export interface RevisedDraft {
  readonly content: DraftContent;
  readonly revision: string;
}

const timeout = 15_000;

@Injectable({ providedIn: 'root' })
export class AdminApi {
  private readonly http = inject(HttpClient);

  /** Null when nobody is signed in. */
  staff(): Promise<Staff | null> {
    return firstValueFrom(this.http.get<Staff | null>('/api/staff/session', { timeout }));
  }

  signIn(email: string, password: string): Promise<Staff> {
    return firstValueFrom(
      this.http.post<Staff>('/api/staff/session', { email, password }, { timeout }),
    );
  }

  async signOut(): Promise<void> {
    await firstValueFrom(this.http.delete('/api/staff/session', { timeout }));
  }

  forms(): Promise<readonly AdminForm[]> {
    return firstValueFrom(this.http.get<readonly AdminForm[]>('/api/admin/forms', { timeout }));
  }

  sections(): Promise<readonly AdminSection[]> {
    return firstValueFrom(
      this.http.get<readonly AdminSection[]>('/api/admin/sections', { timeout }),
    );
  }

  create(kind: Kind, slug: string, title: string): Promise<{ readonly id: string }> {
    return firstValueFrom(
      this.http.post<{ id: string }>(`/api/admin/${kind}`, { slug, title }, { timeout }),
    );
  }

  draft(kind: Kind, id: string): Promise<RevisedDraft> {
    return firstValueFrom(
      this.http
        .get<DraftContent>(`${pathOf(kind, id)}/draft`, { observe: 'response', timeout })
        .pipe(
          map((reply) => ({
            content: reply.body as DraftContent,
            revision: reply.headers.get('ETag') ?? '',
          })),
        ),
    );
  }

  /** Returns the new revision. */
  save(kind: Kind, id: string, content: DraftContent, revision: string): Promise<string> {
    return firstValueFrom(
      this.http
        .put(`${pathOf(kind, id)}/draft`, content, {
          headers: ifMatch(revision),
          observe: 'response',
          timeout,
        })
        .pipe(map((reply) => reply.headers.get('ETag') ?? '')),
    );
  }

  check(kind: Kind, id: string): Promise<readonly DefinitionError[]> {
    return firstValueFrom(
      this.http
        .post<{
          errors: readonly DefinitionError[];
        }>(`${pathOf(kind, id)}/draft/validate`, null, { timeout })
        .pipe(map(({ errors }) => errors)),
    );
  }

  publish(kind: Kind, id: string, revision: string): Promise<PublishedVersion> {
    return firstValueFrom(
      this.http.post<PublishedVersion>(`${pathOf(kind, id)}/versions`, null, {
        headers: ifMatch(revision),
        timeout,
      }),
    );
  }

  /** The newest version first. */
  versions(kind: Kind, id: string): Promise<readonly (FormVersion | SectionVersion)[]> {
    const versions: Observable<readonly (FormVersion | SectionVersion)[]> = this.http.get<
      readonly (FormVersion | SectionVersion)[]
    >(`${pathOf(kind, id)}/versions`, { timeout });
    return firstValueFrom(versions);
  }

  /** What an admin published, with references to shared sections. */
  version(kind: Kind, id: string, number: number): Promise<DraftContent> {
    return firstValueFrom(
      this.http.get<DraftContent>(`${pathOf(kind, id)}/versions/${String(number)}`, { timeout }),
    );
  }

  async activate(formId: string, versionId: string): Promise<void> {
    await firstValueFrom(
      this.http.put(`${pathOf('forms', formId)}/active-version`, { versionId }, { timeout }),
    );
  }

  dependents(sectionId: string): Promise<readonly DependentForm[]> {
    return firstValueFrom(
      this.http.get<readonly DependentForm[]>(`${pathOf('sections', sectionId)}/dependents`, {
        timeout,
      }),
    );
  }

  publishDependents(sectionId: string, sectionVersion: number): Promise<readonly DependentForm[]> {
    return firstValueFrom(
      this.http.post<readonly DependentForm[]>(
        `${pathOf('sections', sectionId)}/publish-dependents`,
        { sectionVersion },
        { timeout },
      ),
    );
  }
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

/** The ID comes from the address of the page, so it can contain anything. */
function pathOf(kind: Kind, id: string): string {
  return `/api/admin/${kind}/${encodeURIComponent(id)}`;
}

function ifMatch(revision: string): HttpHeaders {
  return new HttpHeaders({ 'If-Match': revision });
}
