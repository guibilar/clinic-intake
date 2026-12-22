import { DOCUMENT, inject, Injectable } from '@angular/core';

/**
 * Knows when a mouse button is down. A press takes the focus from a field at once, but the click comes only with the
 * release. If an error text appears between the two, the pressed button moves away and the browser drops the click.
 */
@Injectable({ providedIn: 'root' })
export class MousePress {
  private pressed = false;
  private waiting: (() => void)[] = [];

  constructor() {
    const document = inject(DOCUMENT);
    const release = () => {
      this.pressed = false;
      // The click event follows the release directly, so this runs after it.
      setTimeout(() => {
        const callbacks = this.waiting;
        this.waiting = [];
        for (const callback of callbacks) callback();
      });
    };
    document.addEventListener('mousedown', () => (this.pressed = true), true);
    document.addEventListener('mouseup', release, true);
    // A drag has no release event.
    document.addEventListener('dragend', release, true);
  }

  /** Runs the callback now, or after the click if a mouse button is down. */
  afterClick(callback: () => void): void {
    if (this.pressed) this.waiting.push(callback);
    else callback();
  }
}
