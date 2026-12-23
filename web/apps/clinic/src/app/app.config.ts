import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  ErrorHandler,
  inject,
  provideBrowserGlobalErrorListeners,
  provideEnvironmentInitializer,
} from '@angular/core';
import {
  provideRouter,
  TitleStrategy,
  withInMemoryScrolling,
  withComponentInputBinding,
  withNavigationErrorHandler,
  withRouterConfig,
} from '@angular/router';
import { routes } from './app.routes';
import { ClientReports, measureVitals, ReportingErrorHandler } from './core/client-reports';
import { loadPageAgain } from './core/load-page-again';
import { PageTitle } from './core/page-title';
import { watchForEnd } from './demo/visitor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(withInterceptors([watchForEnd])),
    provideRouter(
      routes,
      withComponentInputBinding(),
      withInMemoryScrolling({ scrollPositionRestoration: 'enabled' }),
      withNavigationErrorHandler(loadPageAgain),
      // The handler above does everything. Without this, each case is an uncaught error too.
      withRouterConfig({ resolveNavigationPromiseOnError: true }),
    ),
    { provide: TitleStrategy, useExisting: PageTitle },
    { provide: ErrorHandler, useClass: ReportingErrorHandler },
    provideEnvironmentInitializer(() => {
      const reports = inject(ClientReports);
      addEventListener(
        'load',
        () => {
          // A page without a measurement is no problem for the patient, and no error.
          measureVitals(reports).catch(() => undefined);
        },
        { once: true },
      );
    }),
  ],
};
