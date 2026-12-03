import { provideHttpClient } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter } from '@angular/router';
import { catchError, of, timeout } from 'rxjs';
import { routes } from './app.routes';
import { AccountApi } from './core/account-api.service';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(),
    provideAppInitializer(() =>
      inject(AccountApi).session().pipe(timeout(5000), catchError(() => of(null))),
    ),
    provideRouter(routes),
  ],
};
