import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type SubscriptionPlanDurationUnit = 'Week' | 'Month';

export interface SubscriptionPlan {
  id: number;
  name: string;
  sessionCount: number;
  validityDuration: number;
  durationUnit: SubscriptionPlanDurationUnit;
  price: number;
  secondaryActivityType?: Activity | null;
  secondarySessionCount?: number;
}

export interface ActivityPlan extends SubscriptionPlan {
  activityType: Activity;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionPlanApi {
  private readonly http = inject(HttpClient);

  /** Plans for all activities. */
  getAllPlans(): Observable<ActivityPlan[]> {
    return this.http.get<ActivityPlan[]>('/api/subscription-plans/all');
  }

  getAvailablePlans(): Observable<ActivityPlan[]> {
    return this.http.get<ActivityPlan[]>('/api/subscription-plans');
  }
}
