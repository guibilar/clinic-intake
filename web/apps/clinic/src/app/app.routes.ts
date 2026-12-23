import { Route, Routes } from '@angular/router';
import { Home } from './home/home';
import type { Kind } from './admin/admin-api';
import type { Editor } from './admin/editor';
import type { Intake } from './intake/intake';

export const routes: Routes = [
  { path: '', component: Home },
  {
    path: 'diagnostics',
    title: 'Diagnostics',
    loadComponent: () => import('./diagnostics/diagnostics').then((m) => m.Diagnostics),
  },
  {
    path: 'as/:role',
    loadComponent: () => import('./demo/switch-role').then((m) => m.SwitchRole),
  },
  { path: 'intake', pathMatch: 'full', redirectTo: 'intake/1' },
  {
    path: 'intake/:step',
    title: 'Your form',
    loadComponent: () => import('./intake/intake').then((m) => m.Intake),
    // There is no page when the clinic of a visitor ended.
    canDeactivate: [
      (page: Intake | null, _route, _state, next) => page?.canLeave(next.url) ?? true,
    ],
  },
  {
    path: 'admin',
    data: { role: 'admin' },
    loadComponent: () => import('./staff/staff-area').then((m) => m.StaffArea),
    children: [
      {
        path: '',
        title: 'Forms and sections',
        loadComponent: () => import('./admin/overview').then((m) => m.Overview),
      },
      editorOf('forms'),
      editorOf('sections'),
      {
        path: 'integrations',
        title: 'Integrations',
        loadComponent: () => import('./admin/integrations').then((m) => m.Integrations),
      },
      {
        path: 'audit',
        title: 'Audit log',
        loadComponent: () => import('./admin/audit').then((m) => m.Audit),
      },
    ],
  },
  {
    path: 'clinic',
    data: { role: 'clinician' },
    loadComponent: () => import('./staff/staff-area').then((m) => m.StaffArea),
    children: [
      {
        path: '',
        title: 'Submitted forms',
        loadComponent: () => import('./clinic/response-list').then((m) => m.ResponseList),
      },
      {
        path: 'responses/:id',
        title: 'Submitted form',
        loadComponent: () => import('./clinic/response-summary').then((m) => m.ResponseSummary),
      },
    ],
  },
  { path: '**', redirectTo: '' },
];

function editorOf(kind: Kind): Route {
  return {
    path: `${kind}/:id`,
    title: 'Edit',
    data: { kind },
    loadComponent: () => import('./admin/editor').then((m) => m.Editor),
    // There is no page while the staff area shows the sign-in form in its place.
    canDeactivate: [(page: Editor | null) => page?.canLeave() ?? true],
  };
}
