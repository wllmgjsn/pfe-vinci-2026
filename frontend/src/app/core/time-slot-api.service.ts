import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type DayOfWeek =
  | 'Monday'
  | 'Tuesday'
  | 'Wednesday'
  | 'Thursday'
  | 'Friday'
  | 'Saturday'
  | 'Sunday';

/** Créneau de la semaine type renvoyé par /api/timeslots (entité TimeSlot côté backend). */
export interface TimeSlot {
  id: number;
  activityType: Activity;
  dayOfWeek: DayOfWeek;
  startTime: string;
  defaultCoachId: number | null;
}

/** Corps de POST et PUT /api/timeslots. startTime au format "HH:mm". */
export interface TimeSlotRequest {
  activityType: Activity;
  dayOfWeek: DayOfWeek;
  startTime: string;
}

@Injectable({ providedIn: 'root' })
export class TimeSlotApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/timeslots';

  getAll(activity: Activity): Observable<TimeSlot[]> {
    return this.http.get<TimeSlot[]>(this.baseUrl, { params: { activity } });
  }

  create(request: TimeSlotRequest): Observable<TimeSlot> {
    return this.http.post<TimeSlot>(this.baseUrl, request);
  }

  update(id: number, request: TimeSlotRequest): Observable<TimeSlot> {
    return this.http.put<TimeSlot>(`${this.baseUrl}/${id}`, request);
  }

  delete(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`);
  }
}
