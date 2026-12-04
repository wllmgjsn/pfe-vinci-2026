import { Routes } from '@angular/router';
import { clientGuard } from './core/client.guard';
import { staffGuard } from './core/staff.guard';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'connexion' },
  { path: 'connexion', loadComponent: () => import('./pages/login').then((page) => page.Login) },
  { path: 'inscription', loadComponent: () => import('./pages/registration').then((page) => page.Registration) },
  { path: 'formules', loadComponent: () => import('./pages/subscription-plans').then((page) => page.SubscriptionPlans) },
  {
    path: 'formules/:planId/achat',
    canActivate: [clientGuard],
    loadComponent: () =>
      import('./pages/subscription-purchase/subscription-purchase').then((page) => page.SubscriptionPurchase),
  },
  { path: 'horaire', loadComponent: () => import('./pages/schedule/schedule').then((page) => page.Schedule) },
  {
    path: 'mes-abonnements',
    canActivate: [clientGuard],
    loadComponent: () => import('./pages/my-subscriptions/my-subscription').then((page) => page.MySubscriptions),
  },
  {
    path: 'create-client-profile',
    canActivate: [staffGuard],
    loadComponent: () => import('./pages/create-profile').then((page) => page.UserProfileCreationForm),
  },
  { path: '**', redirectTo: 'connexion' },
];