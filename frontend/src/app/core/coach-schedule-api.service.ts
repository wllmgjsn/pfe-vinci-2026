import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export type CoachSessionStatus = 'Scheduled' | 'Cancelled';
export type CoachScheduleActivity = 'Aquabike' | 'Aquagym' | 'Aquapower';

export interface CoachScheduleSession {
  id: number;
  activityType: CoachScheduleActivity;
  startsAt: string;
  status: CoachSessionStatus;
  maxParticipants: number;
  registeredCount: number;
}

@Injectable({ providedIn: 'root' })
export class CoachScheduleApi {
  private readonly http = inject(HttpClient);

  getMine(): Observable<CoachScheduleSession[]> {
    return this.http.get<CoachScheduleSession[]>('/api/sessions/mine');
  }
}
