import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

export const SUBSCRIPTION_CATEGORIES = [
  {
    name: 'Aquabike',
    path: 'aquabike',
    description: 'Tonifiez votre corps sans douleur, dans la bonne humeur.',
  },
  {
    name: 'Aquapower',
    path: 'aquapower',
    description: "Repoussez vos limites dans l'eau.",
  },
  { name: 'Aquagym', path: 'aquagym', description: 'Gardez la forme tout en douceur.' },
  {
    name: 'Packs mixtes',
    path: 'mixtes',
    description: 'Combinez Aquabike et Aquapower dans un même pack.',
  },
] as const;

@Component({
  imports: [RouterLink],
  templateUrl: './subscription-activities.html',
  styleUrl: './subscription-activities.css',
  host: { class: 'activities-page' },
})
export class SubscriptionActivities {
  protected readonly activities = SUBSCRIPTION_CATEGORIES;
}
