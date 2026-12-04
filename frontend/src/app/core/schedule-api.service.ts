import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export type SessionStatus = 'Scheduled' | 'Cancelled';
export type BookingBlockReason = 'DeadlinePassed' | 'NoActiveSubscription' | 'OutsideValidity' | 'NoCredits';
export type Activity = 'Aquabike' | 'Aquagym' | 'Aquapower';

/** Séance renvoyée par GET /api/sessions (ScheduleSessionResponse côté backend). */
export interface ScheduleSession {
  id: number;
  activityType: Activity;
  startsAt: string;
  maxParticipants: number;
  remainingPlaces: number;
  status: SessionStatus;
  cancellationReason: string | null;
  isBooked: boolean;
  bookingBlockReason: BookingBlockReason | null;
}

export interface BookingResponse {
  sessionId: number;
  remainingPlaces: number;
  remainingCredits: number;
}

@Injectable({ providedIn: 'root' })
export class ScheduleApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/sessions';

  getSchedule(): Observable<ScheduleSession[]> {
    return this.http.get<ScheduleSession[]>(this.baseUrl);
  }

  book(sessionId: number): Observable<BookingResponse> {
    return this.http.post<BookingResponse>(`${this.baseUrl}/${sessionId}/reservations`, {});
  }
}
