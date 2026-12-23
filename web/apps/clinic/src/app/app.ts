import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';
import { Guide } from './demo/guide';
import { Start } from './demo/start';
import { Visitor } from './demo/visitor';
import { StaffSession } from './staff/staff-session';

const ROLES = [
  { role: 'patient', name: 'Patient' },
  { role: 'admin', name: 'Admin' },
  { role: 'clinician', name: 'Clinician' },
] as const;

@Component({
  selector: 'app-root',
  imports: [Guide, RouterLink, RouterOutlet, Start],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header>
      <p class="demo-notice">
        <strong>Demo.</strong> Use invented information only. Do not enter real health data.
      </p>
      <nav aria-label="Main">
        <a class="home" routerLink="/">Clinic Intake</a>
        @if (visitor.isDemo()) {
          <ul aria-label="Your role">
            @for (choice of roles; track choice.role) {
              <li>
                <a
                  [routerLink]="['/as', choice.role]"
                  [attr.aria-current]="choice.role === role() ? 'true' : null"
                  >{{ choice.name }}</a
                >
              </li>
            }
          </ul>
        } @else if (isReady()) {
          <a routerLink="/admin">Staff</a>
        }
      </nav>
      @if (visitor.isDemo()) {
        <!-- At once, because a guide that comes later would move the page down. -->
        <app-guide class="guide" />
      }
    </header>
    <main>
      @if (isReady()) {
        <router-outlet />
      } @else if (visitor.workspace() === null) {
        <app-start />
      } @else {
        <p role="status">Loading…</p>
      }
    </main>
  `,
  styles: `
    .demo-notice {
      margin: 0;
      padding: 0.5rem 1rem;
      background: var(--notice);
      text-align: center;
    }
    nav,
    main {
      max-width: 44rem;
      margin: 0 auto;
      padding: 1rem;
    }
    nav {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 0.5rem 1rem;
    }
    .home {
      font-weight: 700;
      text-decoration: none;
    }
    ul {
      display: flex;
      gap: 0.25rem;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    li a {
      display: block;
      padding: 0.375rem 0.625rem;
      border-radius: 0.5rem;
    }
    [aria-current] {
      background: var(--accent);
      color: var(--on-accent);
      font-weight: 600;
      text-decoration: none;
    }
    .guide {
      display: block;
      box-sizing: border-box;
      max-width: 44rem;
      margin: 0 auto;
      padding: 0 1rem;
    }
  `,
})
export class App {
  protected readonly visitor = inject(Visitor);
  private readonly session = inject(StaffSession);

  protected readonly roles = ROLES;
  protected readonly role = computed(() => this.session.role() ?? 'patient');
  private readonly failed = signal(false);
  /** Without an answer about the clinic, each page tries on its own and says what is wrong. */
  protected readonly isReady = computed(() => {
    const workspace = this.visitor.workspace();
    // Null is an answer too, and it can come later than the failure.
    return !!workspace || (workspace === undefined && this.failed());
  });

  constructor() {
    this.visitor.load().catch(() => {
      this.failed.set(true);
    });
  }
}
