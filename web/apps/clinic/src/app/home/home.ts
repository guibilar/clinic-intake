import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed } from '@angular/core';
import { toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';

interface Workspace {
  readonly name: string;
}

@Component({
  selector: 'app-home',
  imports: [ProblemMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (problem(); as problem) {
      <h1>Clinic Intake</h1>
      <app-problem-message [problem]="problem" />
      <button type="button" (click)="workspace.reload()">Try again</button>
    } @else if (workspace.hasValue()) {
      <h1>{{ workspace.value().name }}</h1>
      <p>Patient intake opens here soon.</p>
    } @else {
      <h1>Clinic Intake</h1>
      <p role="status">Loading…</p>
    }
  `,
})
export class Home {
  protected readonly workspace = httpResource<Workspace>(() => '/api/workspace');
  protected readonly problem = computed(() => {
    const error = this.workspace.error();
    return error ? toApiProblem(error) : null;
  });
}
