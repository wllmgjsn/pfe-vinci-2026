import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

/** Fermeture du centre renvoyée par /api/closures. Dates "yyyy-MM-dd", bornes incluses. */
export interface Closure {
  id: number;
  startDate: string;
  endDate: string;
  reason: string;
}

/** Corps de POST et PUT /api/closures. */
export interface ClosureRequest {
  startDate: string;
  endDate: string;
  reason: string;
}

/** Séances qui seraient annulées et inscrits concernés. */
export interface ClosureImpact {
  sessions: number;
  clients: number;
}

/** Réponse de POST et PUT : la fermeture et ce qui a été annulé. */
export interface SaveClosureResponse {
  closure: Closure;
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

  impact(startDate: string, endDate: string): Observable<ClosureImpact> {
    return this.http.get<ClosureImpact>(`${this.baseUrl}/impact`, { params: { startDate, endDate } });
  }

  create(request: ClosureRequest): Observable<SaveClosureResponse> {
    return this.http.post<SaveClosureResponse>(this.baseUrl, request);
  }

  update(id: number, request: ClosureRequest): Observable<SaveClosureResponse> {
    return this.http.put<SaveClosureResponse>(`${this.baseUrl}/${id}`, request);
  }

  delete(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`);
  }
}
