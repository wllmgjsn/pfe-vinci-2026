import { HttpClient, HttpResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export interface CreateClientProfileRequest {
  firstName: string;
  lastName: string;
  email: string;
  birthDate: string | null;
  address: string;
}

export interface ClientProfile {
  id: number;
  firstName: string;
  lastName: string;
  email: string;
}

export interface ClientSearchResult {
  id: number;
  firstName: string;
  lastName: string;
  email: string | null;
  phoneNumber: string | null;
}

@Injectable({ providedIn: 'root' })
export class ClientApi {
  private readonly http = inject(HttpClient);

  /** Recherche sur le prénom, le nom ou l’e-mail, limitée à 20 résultats par le backend. */
  search(query: string): Observable<ClientSearchResult[]> {
    return this.http.get<ClientSearchResult[]>('/api/clients', { params: { query } });
  }

  /** 201 : profil créé. 200 : un client utilise déjà cet e-mail. */
  createProfile(request: CreateClientProfileRequest): Observable<HttpResponse<ClientProfile>> {
    return this.http.post<ClientProfile>('/api/clients', request, { observe: 'response' });
  }
}
