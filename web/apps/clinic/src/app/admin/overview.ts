import { ChangeDetectionStrategy, Component, inject, resource, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ApiProblem, problemOf, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { FocusOnShow } from '../staff/focus-on-show';
import { StaffSession } from '../staff/staff-session';
import { AdminApi, Kind } from './admin-api';

const REFUSALS: Partial<Record<string, string>> = {
  slug_taken: 'This name is already in use.',
  slug_rejected: 'Use only lower case letters, digits, and hyphens in the name, such as eye-test.',
  title_rejected: 'Enter a title with at most 200 characters.',
};

/** All forms and shared sections of the clinic. */
@Component({
  selector: 'app-overview',
  imports: [FocusOnShow, ProblemMessage, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 appFocusOnShow>Forms and sections</h1>
    @if (all.hasValue()) {
      <h2 id="forms">Forms</h2>
      <ul aria-labelledby="forms">
        @for (form of all.value().forms; track form.id) {
          <li class="row">
            <a [routerLink]="['/admin/forms', form.id]">{{ form.title }}</a>
            <span class="muted">
              {{
                form.activeVersion
                  ? 'Version ' + form.activeVersion + ' is active'
                  : 'Not published'
              }}
            </span>
          </li>
        }
      </ul>
      <h2 id="sections">Shared sections</h2>
      <p>Several forms can use the same section.</p>
      <ul aria-labelledby="sections">
        @for (section of all.value().sections; track section.id) {
          <li class="row">
            <a [routerLink]="['/admin/sections', section.id]">{{ section.title }}</a>
            <span class="muted">
              {{ section.latestVersion ? 'Version ' + section.latestVersion : 'Not published' }}
            </span>
          </li>
        }
      </ul>
      <h2>Create a new one</h2>
      <form (submit)="$event.preventDefault()">
        <label for="title">Title</label>
        <input #title id="title" autocomplete="off" />
        <label for="slug">Name in addresses, such as eye-test. It never changes.</label>
        <input #slug id="slug" autocomplete="off" autocapitalize="none" />
        @if (refusal(); as refusal) {
          <p class="error" role="alert">{{ refusal }}</p>
        }
        <div class="actions">
          <button type="button" (click)="create('forms', slug.value, title.value)">
            Create a form
          </button>
          <button
            type="button"
            class="secondary"
            (click)="create('sections', slug.value, title.value)"
          >
            Create a shared section
          </button>
        </div>
      </form>
    } @else if (all.isLoading()) {
      <p role="status">Loading…</p>
    }
    <p><a routerLink="/admin/integrations">Integrations</a></p>
    <p><a routerLink="/admin/audit">Audit log</a></p>
    @if (problem(); as problem) {
      <app-problem-message [problem]="problem" />
      <button type="button" (click)="all.reload()">Try again</button>
    }
  `,
  styleUrl: '../staff/staff.css',
})
export class Overview {
  private readonly api = inject(AdminApi);
  private readonly session = inject(StaffSession);
  private readonly router = inject(Router);

  protected readonly problem = signal<ApiProblem | null>(null);
  protected readonly refusal = signal('');
  private creating = false;
  protected readonly all = resource({
    // Again after a sign-in, because the session can end while this page is open.
    params: () => (this.session.isAdmin() ? {} : undefined),
    loader: async () => {
      this.problem.set(null);
      try {
        const [forms, sections] = await Promise.all([this.api.forms(), this.api.sections()]);
        return { forms, sections };
      } catch (error) {
        this.fail(error);
        throw error;
      }
    },
  });

  protected async create(kind: Kind, slug: string, title: string): Promise<void> {
    if (this.creating) return;
    this.creating = true;
    this.refusal.set('');
    this.problem.set(null);
    try {
      const { id } = await this.api.create(kind, slug.trim(), title.trim());
      await this.router.navigate(['/admin', kind, id]);
    } catch (error) {
      const refusal = REFUSALS[problemOf(error).code];
      if (refusal) this.refusal.set(refusal);
      else this.fail(error);
    } finally {
      this.creating = false;
    }
  }

  private fail(error: unknown): void {
    if (!this.session.hasEnded(error)) this.problem.set(toApiProblem(error));
  }
}
