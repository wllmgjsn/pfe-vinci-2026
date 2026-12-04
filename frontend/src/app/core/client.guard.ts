import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccountApi } from './account-api.service';

/** Confort d'affichage uniquement : le backend vérifie le rôle à chaque appel. */
export const clientGuard: CanActivateFn = () => {
  const login = inject(Router).parseUrl('/connexion');
  return inject(AccountApi).session().pipe(
    map((session) => session.role === 'Client' || login),
    catchError(() => of(login)),
  );
};
