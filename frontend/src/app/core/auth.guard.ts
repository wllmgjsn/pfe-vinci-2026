import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccountApi } from './account-api.service';

/** Controls what the UI displays. The backend checks the session on every request. */
export const authGuard: CanActivateFn = () => {
  const login = inject(Router).parseUrl('/connexion');
  return inject(AccountApi).session().pipe(
    map((session) => session.mustChangePassword ? login : true),
    catchError(() => of(login)),
  );
};
