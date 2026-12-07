import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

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
  activityType: Activity;
}

@Injectable({ providedIn: 'root' })
export class SubscriptionPlanApi {
  private readonly http = inject(HttpClient);

  /** Les formules de toutes les activités. */
  getAllPlans(): Observable<ActivityPlan[]> {
    return this.http.get<ActivityPlan[]>('/api/subscription-plans/all');
  }

  getAvailablePlans(): Observable<ActivityPlan[]> {
    return this.http.get<ActivityPlan[]>('/api/subscription-plans');
  }

  getAquabikePlans(): Observable<SubscriptionPlan[]> {
    return this.getAvailablePlans().pipe(
      map((plans) => plans.filter((plan) => plan.activityType === 'Aquabike')),
    );
  }
}
