import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type SubscriptionStatus = 'PendingPayment' | 'Upcoming' | 'Active' | 'Expired';

/** Abonnement renvoyé par le backend (SubscriptionResponse). */
export interface Subscription {
  id: number;
  activityType: Activity;
  planName: string;
  status: SubscriptionStatus;
  /** Dates 'YYYY-MM-DD', absentes tant que l'abonnement n'est pas activé. */
  startDate: string | null;
  endDate: string | null;
  sessionCount: number;
  remainingSessions: number;
}

export interface ExtendSubscriptionRequest {
  newEndDate: string;
  reason: string;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionApi {
  private readonly http = inject(HttpClient);

  /** Abonnements du client connecté, y compris ceux en attente de paiement. */
  getMine(): Observable<Subscription[]> {
    return this.http.get<Subscription[]>('/api/subscriptions/me');
  }

  /** Abonnements en cours d'un client, pour les admins et les étudiants. */
  getForClient(clientId: number): Observable<Subscription[]> {
    return this.http.get<Subscription[]>(`/api/clients/${clientId}/subscriptions`);
  }

  /** Réservé aux admins ; l'abonnement doit être un pack actif prolongeable. */
  extendForClient(
    clientId: number,
    subscriptionId: number,
    request: ExtendSubscriptionRequest,
  ): Observable<Subscription> {
    return this.http.put<Subscription>(
      `/api/clients/${clientId}/subscriptions/${subscriptionId}/extend`,
      request,
    );
  }
}
