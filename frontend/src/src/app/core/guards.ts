import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Auth } from './auth.service';
import { Role } from './models';

/** UC37 : sépare l'espace client de l'interface de l'équipe. */
export const roles =
  (...autorises: Role[]): CanActivateFn =>
  (_route, state) => {
    const auth = inject(Auth);
    const router = inject(Router);
    if (!auth.user()) {
      return router.createUrlTree(['/connexion'], { queryParams: { retour: state.url } });
    }
    return auth.a(...autorises) || router.parseUrl(auth.accueil());
  };

export const accueil: CanActivateFn = () => {
  const auth = inject(Auth);
  return inject(Router).parseUrl(auth.user() ? auth.accueil() : '/connexion');
};
