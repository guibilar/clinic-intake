import { DOCUMENT, ErrorHandler, inject } from '@angular/core';
import { NavigationError, Router } from '@angular/router';

/**
 * After a new release, an open page asks for script files that no longer exist, and its links stop working. A full
 * load gets the new version. The first navigation is excluded, because a second full load cannot repair it. Only that
 * one counts as an error of the page.
 */
export function loadPageAgain(error: NavigationError): void {
  if (inject(Router).navigated) inject(DOCUMENT).location.assign(error.url);
  else inject(ErrorHandler).handleError(error.error);
}
