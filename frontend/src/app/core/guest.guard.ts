import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of, timeout } from 'rxjs';
import { AccountApi } from './account-api.service';

export const LOGGED_OUT = 'logged-out';

/** Réserve la page aux visiteurs : une session ouverte renvoie vers l'écran de bienvenue. */
export const guestGuard: CanActivateFn = () => {
  const router = inject(Router);
  // Juste après la déconnexion, inutile d'interroger le serveur.
  if (router.currentNavigation()?.extras.info === LOGGED_OUT) return true;

  const welcome = router.parseUrl('/connexion');
  return inject(AccountApi).session().pipe(
    timeout(5000),
    map(() => welcome),
    // Pas de session, ou serveur injoignable : la page publique reste accessible.
    catchError(() => of(true)),
  );
};
