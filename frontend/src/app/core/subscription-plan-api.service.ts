import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export type SubscriptionPlanDurationUnit = 'Week' | 'Month';

export interface SubscriptionPlan {
  id: number;
  name: string;
  sessionCount: number;
  validityDuration: number;
  durationUnit: SubscriptionPlanDurationUnit;
  price: number;
}

export interface ActivityPlan extends SubscriptionPlan {
  activityType: string;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionPlanApi {
  private readonly http = inject(HttpClient);

  /** Les formules de toutes les activités. */
  getAllPlans(): Observable<ActivityPlan[]> {
    return this.http.get<ActivityPlan[]>('/api/subscription-plans/all');
  }

  getAquabikePlans(): Observable<SubscriptionPlan[]> {
    return this.http.get<SubscriptionPlan[]>('/api/subscription-plans');
  }
}
