import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export interface PurchaseSubscriptionRequest {
  planId: number;
}

export interface PurchaseSummary {
  subscriptionId: number | null;
  planId: number;
  planName: string;
  price: number;
  sessionCount: number;
  /** Waits for the current pack: dates are the latest possible. */
  isQueued: boolean;
  startDate: string;
  endDate: string;
}

export interface PaymentResult {
  subscriptionId: number;
  status: 'Active' | 'Upcoming';
  startDate: string | null;
  endDate: string | null;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionPurchaseApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/subscriptions';

  preview(request: PurchaseSubscriptionRequest): Observable<PurchaseSummary> {
    return this.http.post<PurchaseSummary>(`${this.baseUrl}/preview`, request);
  }

  purchase(request: PurchaseSubscriptionRequest): Observable<PurchaseSummary> {
    return this.http.post<PurchaseSummary>(this.baseUrl, request);
  }

  simulatePayment(subscriptionId: number): Observable<PaymentResult> {
    return this.http.post<PaymentResult>(`${this.baseUrl}/${subscriptionId}/simulate-payment`, {});
  }

  cancel(subscriptionId: number): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/${subscriptionId}/cancel`, {});
  }
}