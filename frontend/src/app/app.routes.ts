import { Routes } from '@angular/router';
import { adminGuard } from './core/admin.guard';
import { staffGuard } from './core/staff.guard';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'connexion' },
  { path: 'connexion', loadComponent: () => import('./pages/login').then((page) => page.Login) },
  { path: 'inscription', loadComponent: () => import('./pages/registration').then((page) => page.Registration) },
  { path: 'horaire', loadComponent: () => import('./pages/schedule/schedule').then((page) => page.Schedule) },
  {
    path: 'create-client-profile',
    canActivate: [staffGuard],
    loadComponent: () => import('./pages/create-profile').then((page) => page.UserProfileCreationForm),
  },
  {
    path: 'gestion/planning',
    canActivate: [adminGuard],
    loadComponent: () => import('./pages/planning-hub/planning-hub').then((page) => page.PlanningHub),
  },
  { path: '**', redirectTo: 'connexion' },
];