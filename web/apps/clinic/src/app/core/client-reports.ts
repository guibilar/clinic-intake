import { DestroyRef, DOCUMENT, ErrorHandler, inject, Injectable } from '@angular/core';
import { ActivatedRouteSnapshot, Router } from '@angular/router';
import { ClientError, ClientReport, ClientVital } from '@clinic-intake/api-client';

/** For one visit of the site. A page that fails in a loop must not send for ever. */
const MAX_ERRORS = 20;
const PAUSE = 1000;

/**
 * Tells the API what goes wrong in this browser. A report has codes, the template of the address, and numbers. It
 * never has the text of an error, because that can contain an answer.
 */
@Injectable({ providedIn: 'root' })
export class ClientReports {
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private readonly unknownTypes = new Set<string>();
  /** Reports by route, because the patient can go on before they leave. */
  private readonly waiting = new Map<string, { errors: ClientError[]; vitals: ClientVital[] }>();
  private count = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    const page = this.document.defaultView;
    const onHidden = () => {
      if (this.document.visibilityState === 'hidden') this.send();
    };
    const onOnline = () => {
      this.send();
    };
    this.document.addEventListener('visibilitychange', onHidden);
    page?.addEventListener('online', onOnline);
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(this.timer);
      this.document.removeEventListener('visibilitychange', onHidden);
      page?.removeEventListener('online', onOnline);
    });
  }

  uncaught(): void {
    this.add({ code: 'uncaught' });
  }

  saveFailed(traceId: string | null): void {
    this.add({
      code: 'save_failed',
      ...(traceId && /^[0-9a-f]{32}$/.test(traceId) && { traceId }),
    });
  }

  /**
   * Once for each type. A form with ten of them has one problem. A draft in the studio does not count, because no
   * patient has it.
   */
  unknownType(type: string): void {
    if (this.unknownTypes.has(type) || this.route().startsWith('/admin')) return;
    this.unknownTypes.add(type);
    // The API refuses a report with a type that is no name.
    this.add({
      code: 'unknown_type',
      ...(/^[a-z][A-Za-z-]{0,39}$/.test(type) && { componentType: type }),
    });
  }

  /** Waits for the next report. The browser knows the last values only when the patient leaves. */
  vital(vital: ClientVital, route: string): void {
    this.of(route).vitals.push(vital);
    if (this.document.visibilityState === 'hidden') this.send();
  }

  /** The template of the current address, such as "/intake/:step". */
  route(): string {
    const parts: string[] = [];
    let route: ActivatedRouteSnapshot | null = this.router.routerState.snapshot.root;
    for (; route; route = route.firstChild) {
      if (route.routeConfig?.path) parts.push(route.routeConfig.path);
    }
    return `/${parts.join('/')}`;
  }

  private add(error: ClientError): void {
    if (this.count >= MAX_ERRORS) return;
    this.count++;
    this.of(this.route()).errors.push(error);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => {
      this.send();
    }, PAUSE);
  }

  private of(route: string): { errors: ClientError[]; vitals: ClientVital[] } {
    const known = this.waiting.get(route) ?? { errors: [], vitals: [] };
    this.waiting.set(route, known);
    return known;
  }

  private send(): void {
    clearTimeout(this.timer);
    const all = [...this.waiting];
    this.waiting.clear();
    for (const [route, { errors, vitals }] of all) {
      // They leave with the next report, or when the connection is back.
      const keep = () => {
        if (errors.length > 0) this.of(route).errors.unshift(...errors);
      };
      const report: ClientReport = { version: this.version(), route, errors, vitals };
      // Not with the HTTP client of Angular, because a failure here must not make another report.
      fetch('/api/client-errors', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(report),
        keepalive: true,
      }).then(
        ({ status }) => {
          if (status === 429 || status >= 500) keep();
        },
        () => {
          keep();
        },
      );
    }
  }

  /** The build puts a hash of the content into the name of the main script, and this names the version exactly. */
  private version(): string {
    const script = this.document.querySelector<HTMLScriptElement>('script[src*="main-"]');
    return /main-([A-Za-z0-9_-]{1,40})\.js/.exec(script?.src ?? '')?.[1] ?? 'development';
  }
}

/** Errors that no code handled. The console keeps them with all details, for a developer at this browser. */
@Injectable()
export class ReportingErrorHandler extends ErrorHandler {
  private readonly reports = inject(ClientReports);

  override handleError(error: unknown): void {
    super.handleError(error);
    this.reports.uncaught();
  }
}

/** Measures how fast the page feels. The library comes after the page, so that it does not make the page slower. */
export async function measureVitals(reports: ClientReports): Promise<void> {
  const { onCLS, onINP, onLCP } = await import('web-vitals');
  const route = reports.route();
  const reported = new Set<string>();
  for (const watch of [onCLS, onINP, onLCP]) {
    watch(({ id, name, value }) => {
      // The library reports a changed value again, but a histogram cannot replace one. The first time counts.
      if (reported.has(id)) return;
      reported.add(id);
      reports.vital({ name, value }, route);
    });
  }
}
