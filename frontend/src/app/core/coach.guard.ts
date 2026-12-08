import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccountApi } from './account-api.service';

export const coachGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AccountApi).session().pipe(
    map((session) =>
      session.mustChangePassword
        ? router.parseUrl('/connexion')
        : session.role === 'Coach' || router.parseUrl('/horaires'),
    ),
    catchError(() => of(router.parseUrl('/connexion'))),
  );
};
