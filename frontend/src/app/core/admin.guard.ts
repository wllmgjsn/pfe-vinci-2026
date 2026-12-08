import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccountApi } from './account-api.service';

/** Confort d'affichage uniquement : le backend vérifie le rôle à chaque appel. */
export const adminGuard: CanActivateFn = () => {
  const login = inject(Router).parseUrl('/connexion');
  return inject(AccountApi).session().pipe(
    map((session) => (!session.mustChangePassword && session.role === 'Admin') || login),
    catchError(() => of(login)),
  );
};
