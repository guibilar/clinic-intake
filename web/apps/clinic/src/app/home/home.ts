import { httpResource } from '@angular/common/http';
import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  viewChild,
} from '@angular/core';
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
    <h1 #heading tabindex="-1">
      {{ workspace.hasValue() ? workspace.value().name : 'Clinic Intake' }}
    </h1>
    @if (workspace.hasValue()) {
      <p>Patient intake opens here soon.</p>
    } @else {
      @if (workspace.isLoading()) {
        <p role="status">Loading…</p>
      } @else if (problem(); as problem) {
        <app-problem-message [problem]="problem" />
      }
      @if (problem()) {
        <!-- Not disabled while it loads, because a disabled button loses the keyboard focus. -->
        <button type="button" [attr.aria-disabled]="workspace.isLoading()" (click)="retry()">
          Try again
        </button>
      }
    }
  `,
})
export class Home {
  protected readonly workspace = httpResource<Workspace>(() => '/api/workspace');
  protected readonly problem = computed(() => {
    const error = this.workspace.error();
    return error ? toApiProblem(error) : null;
  });
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  private retried = false;

  constructor() {
    // The retry button disappears on success, so the focus moves to the content that replaces it.
    afterRenderEffect(() => {
      if (this.workspace.hasValue() && this.retried) {
        this.retried = false;
        this.heading().nativeElement.focus();
      }
    });
  }

  protected retry(): void {
    if (this.workspace.reload()) this.retried = true;
  }
}
