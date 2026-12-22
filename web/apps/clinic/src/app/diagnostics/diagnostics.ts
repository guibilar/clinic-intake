import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiProblem, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';

/** Causes an error on purpose, to check that its ID finds the log and the trace. */
@Component({
  selector: 'app-diagnostics',
  imports: [ProblemMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Diagnostics</h1>
    <p>Cause an error on the server, then use its ID to find the log and the trace.</p>
    <button type="button" [attr.aria-disabled]="running()" (click)="causeError()">
      Cause an error
    </button>
    @if (problem(); as problem) {
      <app-problem-message [problem]="problem" />
    }
  `,
})
export class Diagnostics {
  private readonly http = inject(HttpClient);
  protected readonly running = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);

  protected async causeError(): Promise<void> {
    if (this.running()) return;
    this.running.set(true);
    this.problem.set(null);
    try {
      await firstValueFrom(this.http.post('/api/diagnostics/error', null));
    } catch (error) {
      this.problem.set(toApiProblem(error));
    } finally {
      this.running.set(false);
    }
  }
}
