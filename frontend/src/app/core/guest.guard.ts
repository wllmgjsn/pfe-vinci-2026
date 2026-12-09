import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of, timeout } from 'rxjs';
import { AccountApi } from './account-api.service';

export const LOGGED_OUT = 'logged-out';

/** Restricts the page to guests. Signed-in users are redirected to the welcome screen. */
export const guestGuard: CanActivateFn = () => {
  const router = inject(Router);
  // Skip the server request immediately after signing out.
  if (router.currentNavigation()?.extras.info === LOGGED_OUT) return true;

  const welcome = router.parseUrl('/connexion');
  return inject(AccountApi).session().pipe(
    timeout(5000),
    map(() => welcome),
    // The public page remains accessible when there is no session or the server is unreachable.
    catchError(() => of(true)),
  );
};
