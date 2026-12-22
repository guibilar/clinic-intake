import { DatePipe, DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  resource,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { Delivery } from '@clinic-intake/api-client';
import { ApiProblem, problemOf, toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { FocusOnShow } from '../staff/focus-on-show';
import { pagedList } from '../staff/paged-list';
import { referenceOf } from '../staff/reference';
import { ShowMore } from '../staff/show-more';
import { StaffSession } from '../staff/staff-session';
import { AdminApi } from './admin-api';

const SERVICES: Partial<Record<string, { readonly name: string; readonly text: string }>> = {
  'medication-search': {
    name: 'Medication search',
    text: 'Patients search for a medication. When the search does not work, they type the name.',
  },
  'health-record': {
    name: 'Health record system',
    text: 'It gets each submitted form. When it does not work, the forms wait and are sent later.',
  },
};

const MODES = [
  { value: 'normal', name: 'Works normally' },
  { value: 'slow', name: 'Is slow' },
  { value: 'failing', name: 'Fails' },
  { value: 'rejecting', name: 'Refuses each request' },
];

const STATUSES = [
  { value: '', name: 'All' },
  { value: 'pending', name: 'Waiting' },
  { value: 'sending', name: 'On its way' },
  { value: 'needs-attention', name: 'Needs attention' },
  { value: 'delivered', name: 'Delivered' },
];

const ERRORS: Partial<Record<string, string>> = {
  timeout: 'The system did not answer in time.',
  network: 'The system could not be reached.',
  invalid_response: 'The system gave an answer that we do not understand.',
  interrupted: 'The last attempt ended without a result.',
  unexpected_error: 'An error on our side stopped the attempt.',
};

const REFRESH_TIME = 5000;
/** Five minutes. An open page must not keep the session of somebody who left alive for ever. */
const MAX_REFRESHES = 60;

/** The external systems, and what happened to each submitted form on its way to the health record. */
@Component({
  selector: 'app-integrations',
  imports: [DatePipe, FocusOnShow, ProblemMessage, RouterLink, ShowMore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p><a routerLink="/admin">All forms and sections</a></p>
    <h1 appFocusOnShow>Integrations</h1>
    @if (state.hasValue()) {
      <h2>External systems</h2>
      @if (canSimulate()) {
        <p>
          This is a demo, so you can make a system fail and see what happens. It changes only your
          clinic.
        </p>
      }
      <ul aria-label="External systems">
        @for (service of state.value().services; track service.name) {
          @let known = services[service.name];
          <li class="row">
            <div>
              <strong>{{ known?.name ?? service.name }}</strong>
              <div class="muted">{{ known?.text }}</div>
            </div>
            @if (service.simulatorMode; as mode) {
              <div>
                <label [for]="service.name">
                  Behaviour<span class="visually-hidden"> of {{ known?.name }}</span>
                </label>
                <select #chosen [id]="service.name" (change)="setMode(service.name, mode, chosen)">
                  @for (option of modes; track option.value) {
                    <option [value]="option.value" [selected]="option.value === mode">
                      {{ option.name }}
                    </option>
                  }
                </select>
              </div>
            }
          </li>
        }
      </ul>
    }
    <h2>Deliveries to the health record</h2>
    <p>{{ counts() }}</p>
    <div class="actions">
      <div>
        <label for="status">Status</label>
        <select #wanted id="status" (change)="status.set(wanted.value)">
          @for (option of statuses; track option.value) {
            <option [value]="option.value">{{ option.name }}</option>
          }
        </select>
      </div>
      <button type="button" class="secondary" (click)="refresh()">Refresh</button>
    </div>
    <p role="status">{{ notice() }}</p>
    @if (problem(); as problem) {
      <app-problem-message [problem]="problem" />
    }
    @if (list.page(); as page) {
      <ul aria-label="Deliveries">
        @for (delivery of page.items; track delivery.id) {
          <li class="row">
            <div>
              <strong>{{ statusOf(delivery) }}</strong>
              <div class="muted">
                {{ delivery.slug }} version {{ delivery.version }}, reference
                {{ referenceOf(delivery.responseId) }}, submitted
                {{ delivery.createdAt | date: 'd MMMM y, HH:mm' }}
              </div>
              @if (delivery.deliveredAt) {
                <div class="muted">
                  Delivered {{ delivery.deliveredAt | date: 'd MMMM y, HH:mm:ss' }}, ID there:
                  {{ delivery.externalId }}
                </div>
              } @else if (delivery.lastErrorCode; as code) {
                <div>
                  {{ errorOf(code) }}
                  @if (delivery.nextAttemptAt) {
                    Next attempt: {{ delivery.nextAttemptAt | date: 'd MMMM, HH:mm:ss' }}.
                  }
                </div>
              }
            </div>
            @if (delivery.status === 'needs-attention') {
              <button type="button" class="secondary" (click)="retry(delivery)">
                Try again<span class="visually-hidden">
                  for reference {{ referenceOf(delivery.responseId) }}</span
                >
              </button>
            }
          </li>
        } @empty {
          <li>{{ status() ? 'No delivery has this status.' : 'Nothing was submitted yet.' }}</li>
        }
      </ul>
    }
    <app-show-more [list]="list" />
  `,
  styleUrls: ['../staff/staff.css', './integrations.css'],
})
export class Integrations {
  private readonly api = inject(AdminApi);
  private readonly session = inject(StaffSession);
  private readonly document = inject(DOCUMENT);

  protected readonly services = SERVICES;
  protected readonly modes = MODES;
  protected readonly statuses = STATUSES;
  protected readonly referenceOf = referenceOf;
  protected readonly status = signal('');
  protected readonly notice = signal('');
  protected readonly problem = signal<ApiProblem | null>(null);
  /** The problem is from a look at the state, so the next good look takes it away. */
  private hasLookFailed = false;
  private refreshes = 0;
  /** A refresh keeps the entries that are open. */
  private shown = { status: '', count: 0 };

  protected readonly state = resource({
    params: () => (this.session.isAdmin() ? {} : undefined),
    loader: async () => {
      try {
        const state = await this.api.integrations();
        if (this.hasLookFailed) this.problem.set(null);
        this.hasLookFailed = false;
        return state;
      } catch (error) {
        this.hasLookFailed = true;
        this.fail(error);
        throw error;
      }
    },
  });

  protected readonly list = pagedList(
    () => (this.session.isAdmin() ? this.status() : undefined),
    (status: string, cursor) => this.api.deliveries(status, cursor),
    (error) => this.session.hasEnded(error),
    (status) => (status === this.shown.status ? this.shown.count : 0),
  );

  protected readonly canSimulate = computed(
    () =>
      this.state.hasValue() && this.state.value().services.some((service) => service.simulatorMode),
  );

  protected readonly counts = computed(() => {
    if (!this.state.hasValue()) return this.state.isLoading() ? 'Loading…' : '';
    const { waitingDeliveries, failedDeliveries } = this.state.value();
    if (waitingDeliveries + failedDeliveries === 0) return 'No delivery waits.';
    return `${String(waitingDeliveries)} waiting, ${String(failedDeliveries)} in need of attention`;
  });

  constructor() {
    // Each answer starts the wait for the next one, so a slow API never gets two at the same time.
    effect((onCleanup) => {
      // After a failed look, the connection perhaps comes back.
      const isOpen = this.state.hasValue()
        ? this.state.value().waitingDeliveries > 0
        : this.state.error() !== undefined;
      if (!isOpen) return;
      if (this.refreshes >= MAX_REFRESHES) return;
      const wait = setInterval(() => {
        if (this.document.hidden) return;
        this.refreshes++;
        this.reload();
      }, REFRESH_TIME);
      onCleanup(() => {
        clearInterval(wait);
      });
    });
  }

  protected refresh(): void {
    this.refreshes = 0;
    this.problem.set(null);
    this.reload();
  }

  protected async setMode(
    service: string,
    before: string,
    field: HTMLSelectElement,
  ): Promise<void> {
    const isDone = await this.attempt(
      () => this.api.setSimulatorMode(service, field.value),
      'Changed.',
    );
    if (!isDone) field.value = before;
  }

  protected async retry(delivery: Delivery): Promise<void> {
    await this.attempt(
      () =>
        this.api.retryDelivery(delivery.id).catch((error: unknown) => {
          // Somebody else was faster, and the list shows the result.
          if (problemOf(error).code !== 'delivery_not_failed') throw error;
        }),
      `The delivery of ${referenceOf(delivery.responseId)} starts again.`,
    );
  }

  protected statusOf({ status, attempts }: Delivery): string {
    switch (status) {
      case 'pending':
        return attempts === 0 ? 'Waiting' : `Waiting after attempt ${String(attempts)}`;
      case 'sending':
        return 'On its way';
      case 'delivered':
        return 'Delivered';
      case 'needs-attention':
        return `Needs attention after attempt ${String(attempts)}`;
      default:
        return status;
    }
  }

  protected errorOf(code: string): string {
    const status = /^http_(\d{3})$/.exec(code)?.[1];
    if (status) return `The system answered with the code ${status}.`;
    return ERRORS[code] ?? code;
  }

  private async attempt(change: () => Promise<void>, notice: string): Promise<boolean> {
    this.problem.set(null);
    this.hasLookFailed = false;
    this.notice.set('');
    let isDone = false;
    try {
      await change();
      isDone = true;
      this.notice.set(notice);
    } catch (error) {
      this.fail(error);
    }
    this.refreshes = 0;
    this.reload();
    return isDone;
  }

  private reload(): void {
    this.shown = { status: this.status(), count: this.list.page()?.items.length ?? 0 };
    this.state.reload();
    this.list.reload();
  }

  private fail(error: unknown): void {
    if (!this.session.hasEnded(error)) this.problem.set(toApiProblem(error));
  }
}
