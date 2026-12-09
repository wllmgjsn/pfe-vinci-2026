import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type SubscriptionStatus = 'PendingPayment' | 'Inactive' | 'Active' | 'Expired' | 'Refunded';

export interface SubscriptionActivityBalance {
  activityType: Activity;
  sessionCount: number;
  remainingSessions: number;
}

/** Subscription returned by the backend (SubscriptionResponse). */
export interface Subscription {
  id: number;
  activityType: Activity;
  planName: string;
  status: SubscriptionStatus;
  /** Dates use 'YYYY-MM-DD'. They are absent until a session is booked and provisional while the subscription is inactive. */
  startDate: string | null;
  endDate: string | null;
  sessionCount: number;
  remainingSessions: number;
  activityBalances?: SubscriptionActivityBalance[];
  /** Plan validity duration. Zero means a one-off session. */
  validityDuration: number;
  /** Start of the booked session as an ISO date and time. Null for packs and unbooked sessions. */
  sessionStartsAt: string | null;
  /** Days still available to book under a subscription with reservations that has yet to start. */
  bookableFrom?: string | null;
  bookableUntil?: string | null;
  /** Closure days already included in the end date. */
  closureDays?: number;
}

export interface ExtendSubscriptionRequest {
  newEndDate: string;
  reason: string;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionApi {
  private readonly http = inject(HttpClient);

  /** Current subscriptions for the signed-in client. */
  getMine(): Observable<Subscription[]> {
    return this.http.get<Subscription[]>('/api/subscriptions/me');
  }

  /** Records plans paid for at the counter in the given order. */
  sellAtCounter(
    clientId: number,
    planIds: number[],
    paymentMethod: 'Cash' | 'Card',
    /** Session to book for each one-off, in plan order. */
    oneOffSessionIds: number[],
  ): Observable<void> {
    return this.http.post<void>(`/api/clients/${clientId}/subscriptions`, {
      planIds,
      paymentMethod,
      oneOffSessionIds,
    });
  }

  /** Current subscriptions for a client, available to admins and students. */
  getForClient(clientId: number): Observable<Subscription[]> {
    return this.http.get<Subscription[]>(`/api/clients/${clientId}/subscriptions`);
  }

  updateForClient(
    clientId: number,
    subscriptionId: number,
    request: {
      sessionsUsed: number;
      secondarySessionsUsed?: number | null;
      startDate: string | null;
      endDate: string | null;
      reason: string;
    },
  ): Observable<void> {
    return this.http.put<void>(`/api/clients/${clientId}/subscriptions/${subscriptionId}`, request);
  }

  removeForClient(clientId: number, subscriptionId: number, reason: string): Observable<void> {
    return this.http.post<void>(`/api/clients/${clientId}/subscriptions/${subscriptionId}/remove`, { reason });
  }

  /** Admin only. The subscription must be an active pack eligible for extension. */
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
