import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type SubscriptionStatus = 'PendingPayment' | 'Inactive' | 'Active' | 'Expired' | 'Refunded';

/** Abonnement renvoyé par le backend (SubscriptionResponse). */
export interface Subscription {
  id: number;
  activityType: Activity;
  planName: string;
  status: SubscriptionStatus;
  /** Dates 'YYYY-MM-DD', absentes tant qu'aucune séance n'est réservée ; prévues tant qu'il est non actif. */
  startDate: string | null;
  endDate: string | null;
  sessionCount: number;
  remainingSessions: number;
  /** Durée de validité de la formule ; 0 pour une séance unique. */
  validityDuration: number;
  /** Début de la séance réservée (date et heure ISO) ; null pour un abonnement ou sans réservation. */
  sessionStartsAt: string | null;
  /** Jours encore réservables avec un abonnement qui a des réservations mais n'a pas commencé. */
  bookableFrom?: string | null;
  bookableUntil?: string | null;
  /** Jours de fermeture déjà compris dans la date de fin. */
  closureDays?: number;
}

export interface ExtendSubscriptionRequest {
  newEndDate: string;
  reason: string;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionApi {
  private readonly http = inject(HttpClient);

  /** Abonnements en cours du client connecté. */
  getMine(): Observable<Subscription[]> {
    return this.http.get<Subscription[]>('/api/subscriptions/me');
  }

  /** Enregistre les formules payées au comptoir, dans l'ordre donné. */
  sellAtCounter(
    clientId: number,
    planIds: number[],
    paymentMethod: 'Cash' | 'Card',
    /** La séance à réserver pour chaque séance unique, dans l'ordre des formules. */
    oneOffSessionIds: number[],
  ): Observable<void> {
    return this.http.post<void>(`/api/clients/${clientId}/subscriptions`, {
      planIds,
      paymentMethod,
      oneOffSessionIds,
    });
  }

  /** Abonnements en cours d'un client, pour les admins et les étudiants. */
  getForClient(clientId: number): Observable<Subscription[]> {
    return this.http.get<Subscription[]>(`/api/clients/${clientId}/subscriptions`);
  }

  updateForClient(
    clientId: number,
    subscriptionId: number,
    request: { sessionsUsed: number; startDate: string | null; endDate: string | null; reason: string },
  ): Observable<void> {
    return this.http.put<void>(`/api/clients/${clientId}/subscriptions/${subscriptionId}`, request);
  }

  removeForClient(clientId: number, subscriptionId: number, reason: string): Observable<void> {
    return this.http.post<void>(`/api/clients/${clientId}/subscriptions/${subscriptionId}/remove`, { reason });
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
