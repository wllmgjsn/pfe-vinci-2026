import { registerLocaleData } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import localeFrBe from '@angular/common/locales/fr-BE';
import {
  ApplicationConfig,
  inject,
  LOCALE_ID,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter, withViewTransitions } from '@angular/router';
import { catchError, of, timeout } from 'rxjs';
import { routes } from './app.routes';
import { AccountApi } from './core/account-api.service';

registerLocaleData(localeFrBe);

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(),
    provideAppInitializer(() =>
      inject(AccountApi).session().pipe(timeout(5000), catchError(() => of(null))),
    ),
    // Fondu entre les pages (voir styles.css) ; pas au premier affichage.
    provideRouter(routes, withViewTransitions({ skipInitialTransition: true })),
    { provide: LOCALE_ID, useValue: 'fr-BE' },
  ],
};