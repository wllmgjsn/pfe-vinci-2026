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
    { name: 'Aquabike', path: 'aquabike' },
    { name: 'Aquapower', path: 'aquapower' },
    { name: 'Aquagym', path: 'aquagym' },
    { name: 'Packs mixtes', path: 'mixtes' },
  ];
}
