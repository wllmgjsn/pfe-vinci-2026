import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, OnInit, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  Subscription,
  SubscriptionApi,
  SubscriptionStatus,
} from '../../core/subscription-api.service';

const brusselsTime = new Intl.DateTimeFormat('fr-BE', {
  timeZone: 'Europe/Brussels',
  hour: '2-digit',
  minute: '2-digit',
});

/** UC27 : abonnements en cours, les siens ou ceux d'un client consulté par l'équipe. */
@Component({
  selector: 'app-personal-subscriptions',
  imports: [DatePipe],
  templateUrl: './personal-subscriptions.html',
  styleUrl: './personal-subscriptions.css',
})
export class PersonalSubscriptions implements OnInit {
  private readonly subscriptionApi = inject(SubscriptionApi);

  /** null : le client connecté. */
  readonly clientId = input<number | null>(null);

  protected readonly subscriptions = signal<Subscription[]>([]);
  protected readonly packs = computed(() =>
    this.subscriptions().filter((subscription) => subscription.validityDuration !== 0),
  );
  protected readonly oneOffs = computed(() =>
    this.subscriptions().filter((subscription) => subscription.validityDuration === 0),
  );
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly statusLabels: Record<SubscriptionStatus, string> = {
    Active: 'Actif',
    PendingPayment: 'En attente de paiement',
    Upcoming: 'À venir',
    Expired: 'Expiré',
  };

  protected startTime(startsAt: string): string {
    return brusselsTime.format(new Date(startsAt));
  }

  async ngOnInit(): Promise<void> {
    const clientId = this.clientId();
    const request = clientId === null
      ? this.subscriptionApi.getMine()
      : this.subscriptionApi.getForClient(clientId);
    try {
      this.subscriptions.set(await firstValueFrom(request));
    } catch {
      this.error.set('Impossible de charger les abonnements. Réessayez dans un instant.');
    } finally {
      this.loading.set(false);
    }
  }
}
