import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Staff } from '@clinic-intake/api-client';
import { AdminApi } from './admin-api';

/** Who is signed in. */
@Injectable({ providedIn: 'root' })
export class StaffSession {
  private readonly api = inject(AdminApi);

  /** Undefined until the API answers, and null when nobody is signed in. */
  readonly staff = signal<Staff | null | undefined>(undefined);
  readonly isAdmin = computed(() => this.staff()?.role === 'admin');

  async load(): Promise<void> {
    this.staff.set(await this.api.staff());
  }

  async signIn(email: string, password: string): Promise<void> {
    this.staff.set(await this.api.signIn(email, password));
  }

  async signOut(): Promise<void> {
    await this.api.signOut();
    this.staff.set(null);
  }

  /** A session can end while a page is open. True when the error says so. */
  hasEnded(error: unknown): boolean {
    const ended = error instanceof HttpErrorResponse && error.status === 401;
    if (ended) this.staff.set(null);
    return ended;
  }
}
