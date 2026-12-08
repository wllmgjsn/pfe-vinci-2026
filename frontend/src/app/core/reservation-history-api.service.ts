import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type ReservationHistoryStatus = 'Confirmed' | 'Cancelled' | 'LateCancelled' | 'Present' | 'Absent';

export interface ReservationHistoryEntry {
  sessionId: number;
  startsAt: string;
  activityType: Activity;
  status: ReservationHistoryStatus;
  planName: string;
}

@Injectable({ providedIn: 'root' })
export class ReservationHistoryApi {
  private readonly http = inject(HttpClient);

  getMine(): Observable<ReservationHistoryEntry[]> {
    return this.http.get<ReservationHistoryEntry[]>('/api/reservations/me/history');
  }

  getUpcoming(): Observable<ReservationHistoryEntry[]> {
    return this.http.get<ReservationHistoryEntry[]>('/api/reservations/me/upcoming');
  }

  cancel(sessionId: number, confirmAfterDeadline = false): Observable<{ creditRestored: boolean }> {
    return this.http.post<{ creditRestored: boolean }>(
      `/api/reservations/me/${sessionId}/cancel`,
      { confirmAfterDeadline },
    );
  }
}
