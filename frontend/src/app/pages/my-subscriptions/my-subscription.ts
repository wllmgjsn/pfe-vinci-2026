import { DatePipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  Subscription,
  SubscriptionApi,
  SubscriptionStatus,
} from '../../core/subscription-api.service';

/** UC27 : consulter ses abonnements en cours. */
@Component({
  selector: 'app-my-subscriptions',
  imports: [DatePipe],
  templateUrl: './my-subscriptions.html',
  styles: [':host { display: block; margin: 1.5rem 0 2.5rem; }'],
})
export class MySubscriptions implements OnInit {
  private readonly subscriptionApi = inject(SubscriptionApi);

  protected readonly subscriptions = signal<Subscription[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly statusLabels: Record<SubscriptionStatus, string> = {
    Active: 'Actif',
    PendingPayment: 'En attente de paiement',
    Upcoming: 'À venir',
    Expired: 'Expiré',
  };

  async ngOnInit(): Promise<void> {
    try {
      this.subscriptions.set(await firstValueFrom(this.subscriptionApi.getMine()));
    } catch {
      this.error.set('Impossible de charger vos abonnements. Réessayez dans un instant.');
    } finally {
      this.loading.set(false);
    }
  }
}
