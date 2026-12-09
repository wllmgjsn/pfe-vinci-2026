import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export interface Justificatif {
  clientId: number;
  clientName: string;
  sessionId: number;
  sessionStartsAt: string;
  activityType: string;
  comment: string | null;
  hasProof: boolean;
  proofContentType: string | null;
  submittedAt: string;
  reviewedAt: string | null;
  accepted: boolean | null;
}

@Injectable({ providedIn: 'root' })
export class JustificatifApi {
  private readonly http = inject(HttpClient);

  listPending(): Observable<Justificatif[]> {
    return this.http.get<Justificatif[]>('/api/justificatifs', { params: { pending: true } });
  }

  proof(item: Justificatif): Observable<Blob> {
    return this.http.get(`/api/justificatifs/${item.clientId}/${item.sessionId}/proof`, {
      responseType: 'blob',
    });
  }

  decide(item: Justificatif, accepted: boolean): Observable<void> {
    return this.http.post<void>(
      `/api/justificatifs/${item.clientId}/${item.sessionId}/decision`,
      { accepted },
    );
  }
}
