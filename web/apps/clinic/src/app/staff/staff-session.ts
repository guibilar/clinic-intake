import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Staff } from '@clinic-intake/api-client';
import { firstValueFrom } from 'rxjs';

export type Role = 'admin' | 'clinician';

const PATH = '/api/staff/session';
const timeout = 15_000;

/** Who is signed in. */
@Injectable({ providedIn: 'root' })
export class StaffSession {
  private readonly http = inject(HttpClient);

  /** Undefined until the API answers, and null when nobody is signed in. */
  readonly staff = signal<Staff | null | undefined>(undefined);
  readonly role = computed(() => this.staff()?.role as Role | undefined);
  readonly isAdmin = computed(() => this.role() === 'admin');
  readonly isClinician = computed(() => this.role() === 'clinician');

  async load(): Promise<void> {
    this.staff.set(await firstValueFrom(this.http.get<Staff | null>(PATH, { timeout })));
  }

  async signIn(email: string, password: string): Promise<void> {
    this.staff.set(
      await firstValueFrom(this.http.post<Staff>(PATH, { email, password }, { timeout })),
    );
  }

  async signOut(): Promise<void> {
    await firstValueFrom(this.http.delete(PATH, { timeout }));
    this.staff.set(null);
  }

  /** A session can end while a page is open. True when the error says so. */
  hasEnded(error: unknown): boolean {
    const ended = error instanceof HttpErrorResponse && error.status === 401;
    if (ended) this.staff.set(null);
    return ended;
  }
}
