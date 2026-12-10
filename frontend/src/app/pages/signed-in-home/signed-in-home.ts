import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AccountApi } from '../../core/account-api.service';
import { Dashboard } from './dashboard/dashboard';
import { Welcome } from './welcome/welcome';

/** Navigation info set by the login page so the welcome animation plays after each sign-in. */
export const SIGNED_IN = 'signed-in';

let premiereVisite = true;

/** Landing page after sign-in: the bubble animation, then the role's dashboard. */
@Component({
  imports: [Dashboard, Welcome],
  template: `
    @if (session(); as account) {
      <section aria-labelledby="titre-accueil">
        <app-welcome [firstName]="account.firstName" [role]="account.role" [animated]="anime">
          <app-dashboard [role]="account.role" [animated]="anime" />
        </app-welcome>
      </section>
    }
  `,
})
export class SignedInHome {
  protected readonly session = inject(AccountApi).current;
  /** Returning through the header link skips the animation. */
  protected readonly anime =
    inject(Router).currentNavigation()?.extras.info === SIGNED_IN || premiereVisite;

  constructor() {
    premiereVisite = false;
  }
}
