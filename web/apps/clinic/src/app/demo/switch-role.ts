import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { Router } from '@angular/router';
import { ApiProblem, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { HOME, Role } from '../staff/staff-session';
import { Visitor } from './visitor';

/**
 * Makes the visitor the patient, the admin, or the clinician, and opens a page of that role. It is a page and not a
 * button, so an editor with changes that are not saved can ask before the visitor leaves it.
 */
@Component({
  selector: 'app-switch-role',
  imports: [ProblemMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (problem(); as problem) {
      <app-problem-message [problem]="problem" />
      <button type="button" (click)="switch()">Try again</button>
    } @else {
      <p role="status">Loading…</p>
    }
  `,
})
export class SwitchRole {
  private readonly visitor = inject(Visitor);
  private readonly router = inject(Router);

  /** From the address. An unknown one is the patient. */
  readonly role = input.required<string>();
  /** The page to open, from the query. Without it, the first one of the role. */
  readonly to = input<string>();

  protected readonly problem = signal<ApiProblem | null>(null);

  constructor() {
    // The same page stays when the visitor chooses another role after a problem.
    effect(() => {
      this.role();
      untracked(() => void this.switch());
    });
  }

  protected async switch(): Promise<void> {
    this.problem.set(null);
    const role = this.role() === 'admin' || this.role() === 'clinician' ? this.role() : 'patient';
    try {
      // Without the public demo, the page asks for a password.
      if (this.visitor.isDemo()) await this.visitor.switchTo(role as Role | 'patient');
    } catch (error) {
      this.problem.set(toApiProblem(error));
      return;
    }
    const first = role === 'patient' ? '/' : HOME[role as Role].url;
    await this.router.navigateByUrl(this.to() ?? first, { replaceUrl: true });
  }
}
