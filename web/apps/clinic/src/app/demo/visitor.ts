import {
  HttpClient,
  HttpErrorResponse,
  HttpEvent,
  HttpHandlerFn,
  HttpRequest,
} from '@angular/common/http';
import { computed, inject, Injectable, Injector, signal } from '@angular/core';
import { Workspace } from '@clinic-intake/api-client';
import { catchError, firstValueFrom, Observable, throwError } from 'rxjs';
import { problemOf } from '../core/api-problem';
import { Role, StaffSession } from '../staff/staff-session';

/** The browser did not keep the cookie of the new clinic. */
export const NO_COOKIES = new Error('no_cookies');
const WORKSPACE = '/api/demo/workspace';
/** The API fills a whole clinic, which takes longer than another request. */
const timeout = 30_000;

/** The clinic of this visitor. In the public demo, each visitor has an own one for a day. */
@Injectable({ providedIn: 'root' })
export class Visitor {
  private readonly http = inject(HttpClient);
  private readonly session = inject(StaffSession);

  /** Undefined until the API answers, and null for a visitor who has none yet. */
  readonly workspace = signal<Workspace | null | undefined>(undefined);
  /** False when everybody shares one clinic, and staff sign in with a password. */
  readonly isDemo = computed(() => !!this.workspace()?.expiresAt);
  /** True when the clinic ended while the page was open. */
  readonly hasEnded = signal(false);

  async load(): Promise<void> {
    this.workspace.set(await firstValueFrom(this.http.get<Workspace | null>('/api/workspace')));
    if (this.isDemo()) await this.session.load();
  }

  async start(): Promise<void> {
    const workspace = await firstValueFrom(this.http.post<Workspace>(WORKSPACE, null, { timeout }));
    // Without its cookie, the next page would say that the clinic ended.
    if (!(await firstValueFrom(this.http.get<Workspace | null>('/api/workspace')))) {
      throw NO_COOKIES;
    }
    this.session.change(null);
    this.hasEnded.set(false);
    this.workspace.set(workspace);
  }

  async end(): Promise<void> {
    await firstValueFrom(this.http.delete(WORKSPACE, { timeout }));
    this.close();
  }

  async switchTo(role: Role | 'patient'): Promise<void> {
    if (role === 'patient') await this.session.signOut();
    else await this.session.switchTo(role);
  }

  /** Any request can be the first one after the end. */
  close(): void {
    if (this.workspace()) this.hasEnded.set(true);
    this.workspace.set(null);
  }
}

/** Brings the visitor back to the start when their clinic is gone. */
export function watchForEnd(
  request: HttpRequest<unknown>,
  next: HttpHandlerFn,
): Observable<HttpEvent<unknown>> {
  // Not the visitor itself, because that needs the client which this function belongs to.
  const injector = inject(Injector);
  return next(request).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && problemOf(error).code === 'no_workspace') {
        injector.get(Visitor).close();
      }
      return throwError(() => error);
    }),
  );
}
