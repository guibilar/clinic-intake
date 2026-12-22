import { inject, Injectable } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';

/** Every page title says that this is a demo. */
@Injectable({ providedIn: 'root' })
export class PageTitle extends TitleStrategy {
  private readonly title = inject(Title);

  override updateTitle(snapshot: RouterStateSnapshot): void {
    this.setPage(this.buildTitle(snapshot));
  }

  /** For a page whose name comes from its content. */
  setPage(page: string | undefined): void {
    this.title.setTitle(page ? `${page} – Clinic Intake (demo)` : 'Clinic Intake (demo)');
  }
}
