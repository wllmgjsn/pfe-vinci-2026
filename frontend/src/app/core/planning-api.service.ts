import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

/** Durée d'une séance en minutes (Session.DurationMinutes côté backend). */
export const SESSION_DURATION_MINUTES = 45;

/** Nombre maximal de semaines générées en une fois (PlanningEndpoints.MaxWeeks côté backend). */
export const MAX_PLANNING_WEEKS = 12;

/** Séance du planning, pas encore enregistrée. startsAt en ISO UTC, timeSlotId null si ajoutée à la main. */
export interface PlannedSession {
  activityType: Activity;
  startsAt: string;
  maxParticipants: number;
  timeSlotId: number | null;
}

/** Fermeture du centre (activityType null) ou d'une activité. Dates au format "yyyy-MM-dd", bornes incluses. */
export interface PlanningClosure {
  startDate: string;
  endDate: string;
  reason: string | null;
  activityType: Activity | null;
}

/** Réponse de GET /api/planning/proposal. from et to au format "yyyy-MM-dd". */
export interface PlanningProposal {
  from: string;
  to: string;
  closures: PlanningClosure[];
  sessions: PlannedSession[];
}

@Injectable({ providedIn: 'root' })
export class PlanningApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/planning';

  propose(weeks: number): Observable<PlanningProposal> {
    return this.http.get<PlanningProposal>(`${this.baseUrl}/proposal`, { params: { weeks } });
  }

  save(from: string, to: string, sessions: PlannedSession[]): Observable<{ created: number }> {
    return this.http.post<{ created: number }>(this.baseUrl, { from, to, sessions });
  }
}
