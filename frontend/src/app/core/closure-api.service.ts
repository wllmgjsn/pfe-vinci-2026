import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

/**
 * Fermeture renvoyée par /api/closures. Dates "yyyy-MM-dd", bornes incluses.
 * activityType null = tout le centre.
 */
export interface Closure {
  id: number;
  startDate: string;
  endDate: string;
  reason: string;
  activityType: Activity | null;
}

/** Corps de POST /api/closures : aucune activité ou les trois = une fermeture de tout le centre. */
export interface CreateClosureRequest {
  startDate: string;
  endDate: string;
  reason: string;
  activityTypes: Activity[];
}

/** Corps de PUT /api/closures/{id}. */
export interface UpdateClosureRequest {
  startDate: string;
  endDate: string;
  reason: string;
  activityType: Activity | null;
}

/** Séances qui seraient annulées et inscrits concernés. */
export interface ClosureImpact {
  sessions: number;
  clients: number;
}

/** Réponse de POST et PUT : les fermetures enregistrées et ce qui a été annulé. */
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

  /** activityTypes vide = tout le centre. */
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
