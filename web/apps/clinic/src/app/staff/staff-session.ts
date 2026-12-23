import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { Staff } from '@clinic-intake/api-client';
import { firstValueFrom } from 'rxjs';
import { problemOf } from '../core/api-problem';

export type Role = 'admin' | 'clinician';

/** The first page of each role. */
export const HOME: Record<Role, { readonly url: string; readonly name: string }> = {
  admin: { url: '/admin', name: 'Forms and sections' },
  clinician: { url: '/clinic', name: 'Submitted forms' },
};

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

  private loading: Promise<void> | null = null;
  /** The number of changes in this tab. An answer from before the last one is old. */
  private changes = 0;

  /** The header and a page can both ask at the start. That is one request. */
  load(): Promise<void> {
    const before = this.changes;
    this.loading ??= firstValueFrom(this.http.get<Staff | null>(PATH, { timeout }))
      .then((staff) => {
        if (before === this.changes) this.staff.set(staff);
      })
      .finally(() => (this.loading = null));
    return this.loading;
  }

  /** In the public demo, a visitor can be each member of staff without a password. */
  async switchTo(role: Role): Promise<void> {
    this.change(
      await firstValueFrom(this.http.post<Staff>('/api/demo/staff-session', { role }, { timeout })),
    );
  }

  async signIn(email: string, password: string): Promise<void> {
    this.change(
      await firstValueFrom(this.http.post<Staff>(PATH, { email, password }, { timeout })),
    );
  }

  async signOut(): Promise<void> {
    await firstValueFrom(this.http.delete(PATH, { timeout }));
    this.change(null);
  }

  change(staff: Staff | null): void {
    this.changes++;
    this.staff.set(staff);
  }

  /**
   * A session can end while a page is open. True when the error says so. Somebody else can also sign in with another
   * tab, and then this tab must not keep the answers of patients or lose the changes of an admin.
   */
  hasEnded(error: unknown): boolean {
    const { status, code } = problemOf(error);
    const ended = status === 401 || code === 'role_not_allowed';
    if (ended) this.change(null);
    return ended;
  }
}
