import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccountApi } from './account-api.service';

/** UI only: the backend checks the role on every call. */
export const clientGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AccountApi).session().pipe(
    map((session) => session.mustChangePassword
      ? router.parseUrl('/connexion')
      : session.role === 'Client' || router.parseUrl('/formules')),
    catchError(() => of(router.parseUrl('/connexion'))),
  );
};