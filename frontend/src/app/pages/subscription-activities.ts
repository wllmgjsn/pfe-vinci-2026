import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  imports: [RouterLink],
  templateUrl: './subscription-activities.html',
  styleUrl: './subscription-activities.css',
  host: { class: 'activities-page' },
})
export class SubscriptionActivities {
  protected readonly activities = [
    // Same illustrations as the public home page.
    { name: 'Aquabike', path: 'aquabike', images: ['accueil/aquabike.svg'] },
    { name: 'Aquapower', path: 'aquapower', images: ['accueil/aquapower.svg'] },
    { name: 'Aquagym', path: 'aquagym', images: ['accueil/aquagym.svg'] },
    { name: 'Packs mixtes', path: 'mixtes', images: ['accueil/packs.svg'] },
  ];
}
