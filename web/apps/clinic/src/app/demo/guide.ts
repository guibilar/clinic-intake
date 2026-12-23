import { DatePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { NavigationStart, Router, RouterLink } from '@angular/router';
import { ApiProblem, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { Role } from '../staff/staff-session';
import { Visitor } from './visitor';

interface Step {
  readonly title: string;
  readonly tasks: readonly string[];
  /** What the visitor sees when the step worked, and why it matters. */
  readonly result: string;
  readonly role: Role | 'patient';
  readonly to?: string;
  readonly link: string;
}

/** The demo story of docs/01-vision-and-scope.md. */
const STEPS: readonly Step[] = [
  {
    title: 'One application, different forms',
    tasks: [
      'Open the forms as a patient.',
      'Look at Dermatology intake, then come back and start Cardiology intake.',
    ],
    result:
      'The questions are different, but the page is the same. The server sends each form as data, and no form is in the code of the page.',
    role: 'patient',
    link: 'Open the forms as a patient',
  },
  {
    title: 'Questions that follow an answer',
    tasks: [
      'In Cardiology intake, answer the questions until the step Lifestyle.',
      'Answer Yes to “Do you smoke?”.',
      'Do not send the form yet. You need it in step 4.',
    ],
    result:
      'New questions appear at once. The rule for that is a part of the form, and the server checks it again.',
    role: 'patient',
    to: '/intake',
    link: 'Continue your form',
  },
  {
    title: 'An admin changes the form',
    tasks: [
      'As the admin, open Cardiology intake, and then the section Lifestyle.',
      'Add a question with the type Yes or no, such as “Do you sleep well?”.',
      'Press Publish.',
    ],
    result: 'A new version is active, without a release of the software.',
    role: 'admin',
    link: 'Open the forms as the admin',
  },
  {
    title: 'An open form keeps its version',
    tasks: [
      'As the patient, press Continue and look at Lifestyle: your question is not there.',
      'Finish that form and send it.',
      'Start a new Cardiology intake, and find your question in Lifestyle.',
    ],
    result:
      'A patient who is halfway never sees the questions change. Only a new form uses the new version.',
    role: 'patient',
    link: 'Go back to the patient',
  },
  {
    title: 'A clinician reads the answers',
    tasks: [
      'As the clinician, open a submitted form.',
      'Look at the flags, then mark the form as reviewed.',
    ],
    result:
      'Each answer stands next to the exact question that the patient saw. The rules of the form raise the flags.',
    role: 'clinician',
    link: 'Open the submitted forms as the clinician',
  },
  {
    title: 'The admin takes the change back',
    tasks: [
      'As the admin, open Cardiology intake.',
      'Under Versions, press Make active next to the version before yours.',
    ],
    result:
      'New patients get the earlier version again. Nothing is lost: each version stays, and the audit log shows who did what.',
    role: 'admin',
    link: 'Open the forms as the admin',
  },
  {
    title: 'Another system fails',
    tasks: [
      'On the page Integrations, set the health record system to Fails.',
      'As the patient, send one more form. It works as before.',
      'As the admin, see on Integrations that its delivery waits.',
      'Set the system to Works normally.',
    ],
    result:
      'The delivery completes by itself after a short time. A failure outside never stops a patient.',
    role: 'admin',
    to: '/admin/integrations',
    link: 'Open Integrations as the admin',
  },
];

const STORAGE_KEY = 'clinic-demo-step';

/** Leads a visitor through the demo story. It only explains and links, so nothing depends on it. */
@Component({
  selector: 'app-guide',
  imports: [DatePipe, ProblemMessage, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <details [open]="isOpen()" (toggle)="isOpen.set(details.open)" #details>
      <summary>
        Guide: step {{ index() + 1 }} of {{ steps.length }}
        @if (!isOpen()) {
          <span class="title">{{ step().title }}</span>
        }
      </summary>
      <div class="content">
        <h2 #heading tabindex="-1">{{ step().title }}</h2>
        <ol>
          @for (task of step().tasks; track task) {
            <li>{{ task }}</li>
          }
        </ol>
        <p>{{ step().result }}</p>
        <p>
          <a [routerLink]="['/as', step().role]" [queryParams]="step().to ? { to: step().to } : {}">
            {{ step().link }}
          </a>
        </p>
        @if (index() === steps.length - 1) {
          <p>
            That was the whole story. You can go on to try things, or read
            <a href="https://github.com/guibilar/clinic-intake">how it works</a>.
          </p>
        }
        <div class="actions">
          <button
            type="button"
            class="secondary"
            [attr.aria-disabled]="index() === 0"
            (click)="move(-1)"
          >
            Previous step
          </button>
          <button
            type="button"
            [attr.aria-disabled]="index() === steps.length - 1"
            (click)="move(1)"
          >
            Next step
          </button>
        </div>
        <p class="end">
          Your clinic is deleted on
          {{ visitor.workspace()?.expiresAt | date: 'd MMMM, HH:mm' }}.
          <button type="button" class="link" (click)="end()">Delete it now</button>
        </p>
        @if (problem(); as problem) {
          <app-problem-message [problem]="problem" />
        }
      </div>
    </details>
  `,
  styles: `
    details {
      border: 1px solid var(--line);
      border-radius: 0.5rem;
      background: var(--surface);
    }
    summary {
      padding: 0.75rem 1rem;
      font-weight: 600;
      cursor: pointer;
    }
    .title {
      display: block;
      color: var(--muted);
      font-weight: 400;
    }
    .content {
      padding: 0 1rem 0.5rem;
    }
    h2 {
      margin: 0.25rem 0;
      font-size: 1.125rem;
    }
    ol {
      margin: 0.5rem 0;
      padding-left: 1.5rem;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: 0.75rem;
    }
    .end {
      color: var(--muted);
      font-size: 0.875rem;
    }
    .link {
      min-height: 1.5rem;
      padding: 0;
      background: none;
      color: var(--accent);
      font-weight: 400;
      text-decoration: underline;
    }
  `,
})
export class Guide {
  protected readonly visitor = inject(Visitor);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');

  protected readonly steps = STEPS;
  protected readonly isOpen = signal(true);
  protected readonly index = signal(this.readIndex());
  protected readonly step = computed(() => STEPS[this.index()] as Step);
  protected readonly problem = signal<ApiProblem | null>(null);

  constructor() {
    const router = inject(Router);
    router.events.pipe(takeUntilDestroyed()).subscribe((event) => {
      // On a phone, the open guide would cover the page that the visitor asked for. The first page is no such choice.
      if (
        event instanceof NavigationStart &&
        router.navigated &&
        matchMedia('(max-width: 40rem)').matches
      ) {
        this.isOpen.set(false);
      }
    });
  }

  protected move(by: 1 | -1): void {
    const index = this.index() + by;
    if (!STEPS[index]) return;
    this.index.set(index);
    // So that a screen reader reads the new step.
    this.heading().nativeElement.focus();
    try {
      localStorage.setItem(STORAGE_KEY, `${this.visitor.workspace()?.expiresAt ?? ''} ${index}`);
    } catch {
      // A browser without storage starts the guide again on a reload.
    }
  }

  protected async end(): Promise<void> {
    if (!confirm('Delete your clinic and everything in it?')) return;
    this.problem.set(null);
    try {
      await this.visitor.end();
    } catch (error) {
      this.problem.set(toApiProblem(error));
    }
  }

  /** The step of this clinic. Another clinic starts at the first one. */
  private readIndex(): number {
    try {
      const [clinic, index] = (localStorage.getItem(STORAGE_KEY) ?? '').split(' ');
      const step = Number(index);
      return clinic === this.visitor.workspace()?.expiresAt && STEPS[step] ? step : 0;
    } catch {
      return 0;
    }
  }
}
