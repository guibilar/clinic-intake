import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { LIMITS } from '@clinic-intake/form-view';
import { ApiProblem } from './api-problem';

@Component({
  selector: 'app-problem-message',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div role="alert">
      @if (limit(); as limit) {
        <p>{{ limit }}</p>
      } @else if (problem().unreachable) {
        <p>We could not reach the clinic. Check your connection and try again.</p>
      } @else {
        <p>Something went wrong. Please try again.</p>
      }
      <!-- A limit is not an error, so nobody has to report it. -->
      @if (!limit() && problem().traceId; as traceId) {
        <p>
          Error ID: <code data-testid="error-id">{{ traceId }}</code>
        </p>
      }
    </div>
  `,
  styles: `
    div {
      margin: 1rem 0;
      padding: 0.25rem 1rem;
      border-left: 4px solid var(--danger);
      background: var(--surface);
    }
    code {
      overflow-wrap: anywhere;
    }
  `,
})
export class ProblemMessage {
  readonly problem = input.required<ApiProblem>();
  protected readonly limit = computed(() => LIMITS[this.problem().code]);
}
