import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuditEntry } from '@clinic-intake/api-client';
import { ProblemMessage } from '../core/problem-message';
import { FocusOnShow } from '../staff/focus-on-show';
import { pagedList } from '../staff/paged-list';
import { referenceOf } from '../staff/reference';
import { StaffSession } from '../staff/staff-session';
import { AdminApi } from './admin-api';

const ACTIONS: Partial<Record<string, string>> = {
  'response.submitted': 'submitted a form',
  'response.read': 'read the answers of a patient',
  'response.exported': 'exported the answers of a patient',
  'response.reviewed': 'marked a submitted form as reviewed',
  'form.published': 'published a form',
  'form.rolled_back': 'went back to an earlier version of a form',
  'form.activated': 'made a newer version of a form active',
  'section.published': 'published a shared section',
};

/** Who did what, the newest entry first. It never shows an answer. */
@Component({
  selector: 'app-audit',
  imports: [DatePipe, FocusOnShow, ProblemMessage, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p><a routerLink="/admin">All forms and sections</a></p>
    <h1 appFocusOnShow>Audit log</h1>
    <p>
      Who read, submitted, or reviewed answers, and who published a form. Nobody can change this
      list.
    </p>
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
        } @empty {
          <li>Nothing has happened yet.</li>
        }
      </ul>
      @if (page.next) {
        <button type="button" class="secondary" (click)="list.more()">Show more</button>
      }
    } @else if (list.isLoading()) {
      <p role="status">Loading…</p>
    }
    @if (list.problem(); as problem) {
      <app-problem-message [problem]="problem" />
      @if (!list.page()) {
        <button type="button" (click)="list.reload()">Try again</button>
      }
    }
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

  /** A newer API can record more actions than this page knows. */
  protected textOf({ action }: AuditEntry): string {
    return ACTIONS[action] ?? action;
  }

  protected reference({ action, targetId }: AuditEntry): string {
    return action.startsWith('response.') ? `, reference ${referenceOf(targetId)}` : '';
  }

  protected linkOf({ action, targetId }: AuditEntry): string[] | null {
    if (action.startsWith('form.')) return ['/admin/forms', targetId];
    return action.startsWith('section.') ? ['/admin/sections', targetId] : null;
  }
}
