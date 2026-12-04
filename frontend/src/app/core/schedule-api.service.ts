import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export type SessionStatus = 'Scheduled' | 'Cancelled';
export type Activity = 'Aquabike' | 'Aquagym' | 'Aquapower';
export type AttendanceStatus = 'Present' | 'Absent';

/** Séance renvoyée par GET /api/sessions (ScheduleSessionResponse côté backend). */
export interface ScheduleSession {
  id: number;
  activityType: Activity;
  startsAt: string;
  maxParticipants: number;
  remainingPlaces: number;
  status: SessionStatus;
  cancellationReason: string | null;
}

/** Participant renvoyé par GET /api/sessions/{id}/participants. */
export interface SessionParticipant {
  clientId: number;
  firstName: string;
  lastName: string;
  status: string;
  subscriptionPlanName: string;
  subscriptionStatus: string;
}

@Injectable({ providedIn: 'root' })
export class ScheduleApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/sessions';

  getSchedule(): Observable<ScheduleSession[]> {
    return this.http.get<ScheduleSession[]>(this.baseUrl);
  }

  getParticipants(sessionId: number): Observable<SessionParticipant[]> {
    return this.http.get<SessionParticipant[]>(`${this.baseUrl}/${sessionId}/participants`);
  }

  updateAttendance(
    sessionId: number,
    clientId: number,
    status: AttendanceStatus,
  ): Observable<void> {
    return this.http.put<void>(
      `${this.baseUrl}/${sessionId}/participants/${clientId}/attendance`,
      { status },
    );
  }
}
