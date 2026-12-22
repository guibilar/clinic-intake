import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { Router, RouterOutlet } from '@angular/router';
import { ApiProblem, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { problemOf } from './admin-api';
import { FocusOnShow } from './focus-on-show';
import { StaffSession } from './staff-session';

/** The frame of all staff pages. It shows the sign-in form instead of a page until an admin is signed in. */
@Component({
  selector: 'app-staff-area',
  imports: [FocusOnShow, ProblemMessage, RouterOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let staff = session.staff();
    @if (staff) {
      <p class="bar">
        <span>{{ staff.name }}</span>
        <button type="button" class="secondary" (click)="signOut()">Sign out</button>
      </p>
      @if (!session.isAdmin()) {
        <h1 appFocusOnShow>You have no access to this page</h1>
        <p>Only an admin can edit forms.</p>
      }
    } @else if (staff === null) {
      @if (open()) {
        <p role="alert">
          Your session ended. Sign in again to continue. Your changes are still here.
        </p>
        <h2>Sign in</h2>
      } @else {
        <h1 appFocusOnShow>Sign in</h1>
      }
      <form (submit)="$event.preventDefault(); signIn(email.value, password)">
        <label for="email">Email address</label>
        <input #email id="email" type="email" autocomplete="username" required />
        <label for="password">Password</label>
        <input #password id="password" type="password" autocomplete="current-password" required />
        @if (refusal(); as refusal) {
          <p class="error" role="alert">{{ refusal }}</p>
        }
        <button type="submit" [attr.aria-disabled]="busy()">Sign in</button>
      </form>
    } @else if (!problem()) {
      <p role="status">Loading…</p>
    }
    @if (problem(); as problem) {
      <app-problem-message [problem]="problem" />
      @if (staff === undefined) {
        <button type="button" (click)="load()">Try again</button>
      }
    }
    <!-- It stays when the session ends, because an editor can have changes that are not saved. -->
    @if (open()) {
      <router-outlet />
    }
  `,
  styleUrl: './admin.css',
})
export class StaffArea {
  protected readonly session = inject(StaffSession);
  private readonly router = inject(Router);

  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly refusal = signal('');
  protected readonly problem = signal<ApiProblem | null>(null);

  constructor() {
    effect(() => {
      if (this.session.isAdmin()) this.open.set(true);
      else if (this.session.staff()) this.open.set(false);
    });
    void this.load();
  }

  protected async load(): Promise<void> {
    this.problem.set(null);
    try {
      await this.session.load();
    } catch (error) {
      this.problem.set(toApiProblem(error));
    }
  }

  protected async signIn(email: string, password: HTMLInputElement): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.refusal.set('');
    this.problem.set(null);
    try {
      await this.session.signIn(email, password.value);
    } catch (error) {
      const { code } = problemOf(error);
      if (code === 'wrong_credentials') {
        this.refusal.set('This email address or password is not correct.');
      } else if (code === 'too_many_attempts') {
        this.refusal.set('Too many attempts. Wait one minute, then try again.');
      } else {
        this.problem.set(toApiProblem(error));
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected async signOut(): Promise<void> {
    // The editor can stop this, when it has changes that are not saved.
    if ((await this.router.navigateByUrl('/admin')) === false) return;
    try {
      await this.session.signOut();
      this.open.set(false);
    } catch (error) {
      this.problem.set(toApiProblem(error));
    }
  }
}
