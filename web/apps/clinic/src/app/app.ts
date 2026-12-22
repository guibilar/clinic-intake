import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header>
      <p class="demo-notice">
        <strong>Demo.</strong> Use invented information only. Do not enter real health data.
      </p>
      <nav>
        <a class="home" routerLink="/">Clinic Intake</a>
        <a routerLink="/admin">Staff</a>
      </nav>
    </header>
    <main><router-outlet /></main>
  `,
  styles: `
    .demo-notice {
      margin: 0;
      padding: 0.5rem 1rem;
      background: var(--notice);
      text-align: center;
    }
    nav,
    main {
      max-width: 44rem;
      margin: 0 auto;
      padding: 1rem;
    }
    nav {
      display: flex;
      justify-content: space-between;
    }
    .home {
      font-weight: 700;
      text-decoration: none;
    }
  `,
})
export class App {}
