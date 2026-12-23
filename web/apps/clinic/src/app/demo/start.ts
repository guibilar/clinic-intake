import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { ApiProblem, problemOf, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { FocusOnShow } from '../staff/focus-on-show';
import { Visitor } from './visitor';

const REFUSALS: Partial<Record<string, string>> = {
  demo_full: 'All demo clinics are in use now. Please try again later.',
  too_many_workspaces:
    'Your network started many demo clinics in the last hour. Please try again in an hour.',
};

/** The first page of the public demo. It creates nothing until the visitor asks for it. */
@Component({
  selector: 'app-start',
  imports: [FocusOnShow, ProblemMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (visitor.hasEnded()) {
      <p role="alert" class="ended">
        Your demo clinic ended. Its data are deleted in a few minutes.
      </p>
    }
    <h1 appFocusOnShow>Forms that a clinic changes without a developer</h1>
    <p>
      Clinic Intake asks patients questions before a visit. The server owns each form. A clinic
      admin edits and publishes it, and this page only shows what the server sends.
    </p>
    <p>
      You get a clinic of your own, with two forms and three submitted answers. You can be the
      patient, the admin, and the clinician. A guide shows the way, and it takes about 10 minutes.
    </p>
    <p>
      <button type="button" [attr.aria-disabled]="busy()" (click)="start()">Start the demo</button>
    </p>
    <p role="status">{{ busy() ? 'We prepare your clinic…' : '' }}</p>
    @if (refusal(); as refusal) {
      <p role="alert">{{ refusal }}</p>
    }
    @if (problem(); as problem) {
      <app-problem-message [problem]="problem" />
    }
    <ul>
      <li>You need no account and no email address.</li>
      <li>
        Only your browser can open your clinic. It gets cookies for that, and none to follow you.
      </li>
      <li>
        After 24 hours, your clinic and everything in it are deleted. A backup copy can stay for 3
        more days.
      </li>
    </ul>
    <p><a href="https://github.com/guibilar/clinic-intake">Source code and documentation</a></p>
  `,
  styles: `
    ul {
      padding-left: 1.25rem;
      color: var(--muted);
    }
    .ended {
      padding: 0.75rem 1rem;
      border-left: 4px solid var(--accent);
      background: var(--surface);
    }
  `,
})
export class Start {
  protected readonly visitor = inject(Visitor);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly refusal = signal('');
  protected readonly problem = signal<ApiProblem | null>(null);

  protected async start(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.refusal.set('');
    this.problem.set(null);
    try {
      const isNew = this.visitor.hasEnded();
      await this.visitor.start();
      // The address can be of a form in the clinic before.
      if (isNew) await this.router.navigateByUrl('/');
    } catch (error) {
      const refusal = REFUSALS[problemOf(error).code];
      if (refusal) this.refusal.set(refusal);
      else this.problem.set(toApiProblem(error));
    } finally {
      this.busy.set(false);
    }
  }
}
