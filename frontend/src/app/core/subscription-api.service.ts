import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type SubscriptionStatus = 'PendingPayment' | 'Upcoming' | 'Active' | 'Expired';

/** Abonnement renvoyé par GET /api/subscriptions/me (SubscriptionResponse côté backend). */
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

@Injectable({ providedIn: 'root' })
export class SubscriptionApi {
  private readonly http = inject(HttpClient);

  /** Abonnements en cours du client connecté. */
  getMine(): Observable<Subscription[]> {
    return this.http.get<Subscription[]>('/api/subscriptions/me');
  }
}
