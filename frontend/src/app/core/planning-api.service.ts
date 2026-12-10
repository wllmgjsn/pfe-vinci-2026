import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

/** Session duration in minutes (Session.DurationMinutes in the backend). */
export const SESSION_DURATION_MINUTES = 45;

/** Maximum number of weeks generated at once (PlanningEndpoints.MaxWeeks in the backend). */
export const MAX_PLANNING_WEEKS = 12;

/** Draft session. startsAt uses ISO UTC and timeSlotId is null for manually added sessions. */
export interface PlannedSession {
  activityType: Activity;
  startsAt: string;
  maxParticipants: number;
  timeSlotId: number | null;
}

/** Closure for the centre (null activityType) or an activity. Dates use the inclusive "yyyy-MM-dd" format. */
export interface PlanningClosure {
  startDate: string;
  endDate: string;
  reason: string | null;
  activityType: Activity | null;
}

/** Response from GET /api/planning/proposal. from and to use "yyyy-MM-dd". */
export interface PlanningProposal {
  from: string;
  to: string;
  closures: PlanningClosure[];
  sessions: PlannedSession[];
}

/**
 * UC46, response from GET /api/planning/coverage. coveredUntil is the date of the last session (null when there
 * is none), requiredUntil is today + the booking horizon. Dates use "yyyy-MM-dd".
 */
export interface PlanningCoverage {
  coveredUntil: string | null;
  requiredUntil: string;
  isSufficient: boolean;
}

@Injectable({ providedIn: 'root' })
export class PlanningApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/planning';

  coverage(): Observable<PlanningCoverage> {
    return this.http.get<PlanningCoverage>(`${this.baseUrl}/coverage`);
  }

  propose(weeks: number): Observable<PlanningProposal> {
    return this.http.get<PlanningProposal>(`${this.baseUrl}/proposal`, { params: { weeks } });
  }

  save(from: string, to: string, sessions: PlannedSession[]): Observable<{ created: number }> {
    return this.http.post<{ created: number }>(this.baseUrl, { from, to, sessions });
  }
}
