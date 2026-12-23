import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { ActivatedRoute, Router, RouterLink, RouterOutlet } from '@angular/router';
import { ApiProblem, problemOf, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { Visitor } from '../demo/visitor';
import { FocusOnShow } from './focus-on-show';
import { HOME, Role, StaffSession } from './staff-session';

/** The frame of all staff pages. It shows the sign-in form instead of a page until somebody with the role is signed in. */
@Component({
  selector: 'app-staff-area',
  imports: [FocusOnShow, ProblemMessage, RouterLink, RouterOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let staff = session.staff();
    @if (staff) {
      <p class="bar">
        <span>{{ staff.name }}</span>
        @if (!visitor.isDemo()) {
          <button type="button" class="secondary" (click)="signOut()">Sign out</button>
        }
      </p>
      @if (elsewhere(); as home) {
        <h1 appFocusOnShow>You have no access to this page</h1>
        <p>
          {{
            role() === 'admin'
              ? 'Only an admin can open it.'
              : 'Only a clinician can see the answers of patients.'
          }}
          Your pages start at <a [routerLink]="home.url">{{ home.name }}</a>.
        </p>
      }
    } @else if (staff === null && visitor.isDemo()) {
      @if (ended()) {
        <p role="alert">
          You changed your role in another tab.
          @if (open()) {
            Your changes are still here.
          }
        </p>
      } @else {
        <h1 appFocusOnShow>This page is for the {{ role() }}</h1>
      }
      <button type="button" [attr.aria-disabled]="busy()" (click)="switchRole()">
        Continue as the {{ role() }}
      </button>
    } @else if (staff === null) {
      @if (ended()) {
        <p role="alert">
          Your session ended. Sign in again to continue.
          @if (open()) {
            Your changes are still here.
          }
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
    @if (open()) {
      <router-outlet />
    }
  `,
  styleUrl: './staff.css',
})
export class StaffArea {
  protected readonly session = inject(StaffSession);
  protected readonly visitor = inject(Visitor);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  /** Who can use the pages in this area. */
  readonly role = input.required<Role>();

  protected readonly open = signal(false);
  protected readonly ended = signal(false);
  /** The first page of somebody who has another role. */
  protected readonly elsewhere = signal<(typeof HOME)[Role] | null>(null);
  protected readonly busy = signal(false);
  protected readonly refusal = signal('');
  protected readonly problem = signal<ApiProblem | null>(null);

  constructor() {
    effect(() => {
      const staff = this.session.staff();
      const role = this.session.role();
      const hasRole = role === this.role();
      untracked(() => {
        this.show(staff === null, hasRole, hasRole || !role ? null : HOME[role]);
      });
    });
    // With a session that ended, the first request of the page says so.
    if (!this.session.staff()) void this.load();
  }

  private show(isSignedOut: boolean, hasRole: boolean, home: (typeof HOME)[Role] | null): void {
    if (home && this.route.snapshot.firstChild?.routeConfig?.path === '') {
      // The link to the staff pages is the same for everybody.
      void this.router.navigateByUrl(home.url, { replaceUrl: true });
      return;
    }
    this.elsewhere.set(home);
    this.ended.set(isSignedOut && (this.open() || this.ended()));
    // An editor can have changes that are not saved, so it stays when the session ends. The answers of a patient must
    // not stay on the screen.
    if (hasRole) this.open.set(true);
    else if (home || this.role() === 'clinician') this.open.set(false);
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

  protected async switchRole(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.problem.set(null);
    try {
      await this.session.switchTo(this.role());
    } catch (error) {
      this.problem.set(toApiProblem(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async signOut(): Promise<void> {
    // The editor can stop this, when it has changes that are not saved.
    // The router also says "false" when the page is already there.
    const { url } = HOME[this.role()];
    if (this.router.url !== url && (await this.router.navigateByUrl(url)) === false) return;
    try {
      await this.session.signOut();
      this.open.set(false);
    } catch (error) {
      this.problem.set(toApiProblem(error));
    }
  }
}
