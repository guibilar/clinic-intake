import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuditEntry } from '@clinic-intake/api-client';
import { FocusOnShow } from '../staff/focus-on-show';
import { pagedList } from '../staff/paged-list';
import { referenceOf } from '../staff/reference';
import { ShowMore } from '../staff/show-more';
import { StaffSession } from '../staff/staff-session';
import { AdminApi } from './admin-api';

const ACTIONS: Partial<Record<string, string>> = {
  'response.submitted': 'submitted a form',
  'response.read': 'read the answers of a patient',
  'response.exported': 'exported the answers of a patient',
  'response.reviewed': 'marked a submitted form as reviewed',
  'delivery.retried': 'started a delivery to the health record again',
  'form.published': 'published a form',
  'form.rolled_back': 'went back to an earlier version of a form',
  'form.activated': 'made a newer version of a form active',
  'section.published': 'published a shared section',
};

/** Who did what, the newest entry first. It never shows an answer. */
@Component({
  selector: 'app-audit',
  imports: [DatePipe, FocusOnShow, RouterLink, ShowMore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p><a routerLink="/admin">All forms and sections</a></p>
    <h1 appFocusOnShow>Audit log</h1>
    <p>
      Who read, submitted, or reviewed answers, and who published a form. Nobody can change this
      list.
    </p>
    <p role="status">{{ summary() }}</p>
    @if (list.page(); as page) {
      <ul aria-label="Audit log">
        @for (entry of page.items; track entry.id) {
          <li class="row">
            <div>
              <strong>{{ entry.staffName ?? 'A patient' }}</strong> {{ textOf(entry) }}
              <div class="muted">
                @if (linkOf(entry); as link) {
                  <a [routerLink]="link">{{ entry.slug }}</a>
                } @else {
                  {{ entry.slug }}
                }
                version {{ entry.version }}{{ reference(entry) }}
              </div>
            </div>
            <span class="muted">{{ entry.occurredAt | date: 'd MMMM y, HH:mm:ss' }}</span>
          </li>
        }
      </ul>
    }
    <app-show-more [list]="list" />
  `,
  styleUrl: '../staff/staff.css',
})
export class Audit {
  private readonly api = inject(AdminApi);
  private readonly session = inject(StaffSession);

  protected readonly list = pagedList(
    () => (this.session.isAdmin() ? {} : undefined),
    (_, cursor) => this.api.audit(cursor),
    (error) => this.session.hasEnded(error),
  );

  protected readonly summary = computed(() => {
    const page = this.list.page();
    if (!page) return this.list.isLoading() ? 'Loading…' : '';
    const count = page.items.length;
    if (count === 0) return 'Nothing has happened yet.';
    if (page.next) return `The newest ${String(count)} entries`;
    return count === 1 ? '1 entry' : `${String(count)} entries`;
  });

  /** A newer API can record more actions than this page knows. */
  protected textOf({ action }: AuditEntry): string {
    return ACTIONS[action] ?? action;
  }

  protected reference({ action, targetId }: AuditEntry): string {
    return /^(response|delivery)\./.test(action) ? `, reference ${referenceOf(targetId)}` : '';
  }

  protected linkOf({ action, targetId }: AuditEntry): string[] | null {
    if (action.startsWith('form.')) return ['/admin/forms', targetId];
    return action.startsWith('section.') ? ['/admin/sections', targetId] : null;
  }
}
