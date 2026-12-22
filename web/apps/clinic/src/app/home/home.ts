import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  Injector,
  resource,
  signal,
  viewChild,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { httpResource } from '@angular/common/http';
import { IntakeResponse, Workspace } from '@clinic-intake/api-client';
import { ApiProblem, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { IntakeApi } from '../intake/intake-api';

/** The patient chooses a form here, or continues the one that this browser started. */
@Component({
  selector: 'app-home',
  imports: [ProblemMessage, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 #heading tabindex="-1">
      {{ workspace.hasValue() ? workspace.value().name : 'Clinic Intake' }}
    </h1>
    @if (page.hasValue()) {
      @let current = page.value().current;
      @if (current && !current.submittedAt) {
        <section class="card">
          <h2>{{ current.formTitle }}</h2>
          <p>You started this form. Your saved answers are still here.</p>
          <a class="button" routerLink="/intake">Continue</a>
        </section>
        <h2>Start a new form</h2>
        <p>After that, you cannot open your saved answers again.</p>
      } @else {
        <p>
          Answer a few questions before your visit. It takes about 5 minutes, and your answers are
          saved while you type.
        </p>
        <h2>Which visit do you have?</h2>
      }
      <ul>
        @for (form of page.value().forms; track form.id) {
          <li>
            <button
              type="button"
              class="form"
              [attr.aria-disabled]="starting()"
              (click)="start(form.id)"
            >
              {{ form.title }}
            </button>
          </li>
        } @empty {
          <li>There are no forms now. Please contact the clinic.</li>
        }
      </ul>
    } @else if (page.isLoading()) {
      <p role="status">Loading…</p>
    }
    @if (problem(); as problem) {
      <app-problem-message [problem]="problem" />
    }
    @if (failed()) {
      <!-- Not disabled while it loads, because a disabled button loses the keyboard focus. -->
      <button type="button" [attr.aria-disabled]="page.isLoading()" (click)="retry()">
        Try again
      </button>
    }
    <!-- The provider of the medication search asks for exactly this text. -->
    <p class="source">
      This product uses publicly available data from the U.S. National Library of Medicine (NLM),
      National Institutes of Health, Department of Health and Human Services; NLM is not responsible
      for the product and does not endorse or recommend this or any other product.
    </p>
  `,
  styles: `
    .source {
      margin-top: 3rem;
      color: var(--muted);
      font-size: 0.8125rem;
    }
    h2 {
      font-size: 1.25rem;
    }
    ul {
      display: grid;
      gap: 0.75rem;
      padding: 0;
      list-style: none;
    }
    .form {
      justify-content: space-between;
      width: 100%;
      min-height: 3.5rem;
      border: 1px solid var(--field-line);
      background: var(--surface);
      color: var(--ink);
      text-align: left;
    }
    .form::after {
      content: '→' / '';
      color: var(--accent);
    }
    .card {
      margin: 1.5rem 0 2rem;
      padding: 0.25rem 1rem 1.25rem;
      border: 1px solid var(--line);
      border-radius: 0.5rem;
      background: var(--surface);
    }
  `,
})
export class Home {
  private readonly api = inject(IntakeApi);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');

  /** Only a name, so the page works without it. */
  protected readonly workspace = httpResource<Workspace>(() => '/api/workspace');
  protected readonly page = resource({ loader: () => this.load() });
  protected readonly problem = signal<ApiProblem | null>(null);
  protected readonly failed = signal(false);
  protected readonly starting = signal(false);

  protected retry(): void {
    this.problem.set(null);
    this.workspace.reload();
    this.page.reload();
  }

  protected async start(formId: string): Promise<void> {
    if (this.starting()) return;
    this.starting.set(true);
    this.problem.set(null);
    try {
      await this.api.start(formId);
      await this.router.navigateByUrl('/intake/1');
    } catch (error) {
      this.problem.set(toApiProblem(error));
    } finally {
      this.starting.set(false);
    }
  }

  private async load(): Promise<{
    forms: Awaited<ReturnType<IntakeApi['forms']>>;
    current: IntakeResponse | null;
  }> {
    try {
      const [forms, current] = await Promise.all([this.api.forms(), this.api.current()]);
      if (this.failed()) {
        this.failed.set(false);
        // The retry button disappears, so the focus moves to the content that replaces it.
        afterNextRender(() => this.heading().nativeElement.focus(), { injector: this.injector });
      }
      return { forms, current: current?.response ?? null };
    } catch (error) {
      this.problem.set(toApiProblem(error));
      this.failed.set(true);
      throw error;
    }
  }
}
