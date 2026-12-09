import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

/** Closure returned by /api/closures. Dates use the inclusive "yyyy-MM-dd" format. A null activityType means the entire centre. */
export interface Closure {
  id: number;
  startDate: string;
  endDate: string;
  reason: string;
  activityType: Activity | null;
}

/** Body of POST /api/closures. Selecting no activities or all three creates a centre-wide closure. */
export interface CreateClosureRequest {
  startDate: string;
  endDate: string;
  reason: string;
  activityTypes: Activity[];
}

/** Request body for PUT /api/closures/{id}. */
export interface UpdateClosureRequest {
  startDate: string;
  endDate: string;
  reason: string;
  activityType: Activity | null;
}

/** Sessions that would be cancelled and the affected participants. */
export interface ClosureImpact {
  sessions: number;
  clients: number;
}

/** POST and PUT response containing the saved closures and their cancellations. */
export interface SaveClosureResponse {
  closures: Closure[];
  cancelledSessions: number;
  notifiedClients: number;
}

@Injectable({ providedIn: 'root' })
export class ClosureApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/closures';

  getByYear(year: number): Observable<Closure[]> {
    return this.http.get<Closure[]>(this.baseUrl, { params: { year } });
  }

  /** An empty activityTypes list means the entire centre. */
  impact(startDate: string, endDate: string, activityTypes: Activity[]): Observable<ClosureImpact> {
    return this.http.get<ClosureImpact>(`${this.baseUrl}/impact`, {
      params: { startDate, endDate, activityTypes },
    });
  }

  create(request: CreateClosureRequest): Observable<SaveClosureResponse> {
    return this.http.post<SaveClosureResponse>(this.baseUrl, request);
  }

  update(id: number, request: UpdateClosureRequest): Observable<SaveClosureResponse> {
    return this.http.put<SaveClosureResponse>(`${this.baseUrl}/${id}`, request);
  }

  delete(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`);
  }
}
