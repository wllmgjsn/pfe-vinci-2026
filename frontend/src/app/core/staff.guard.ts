import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccountApi } from './account-api.service';

export const STAFF_ROLES = ['Admin', 'Student'];

/** Controls what the UI displays. The backend checks the role on every request. */
export const staffGuard: CanActivateFn = () => {
  const login = inject(Router).parseUrl('/connexion');
  return inject(AccountApi).session().pipe(
    map((session) => (!session.mustChangePassword && STAFF_ROLES.includes(session.role)) || login),
    catchError(() => of(login)),
  );
};
