import { HttpClient, HttpResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export interface CreateClientProfileRequest {
  firstName: string;
  lastName: string;
  email: string | null;
  phoneNumber: string;
  birthDate: string | null;
  address: string;
}

export interface ClientProfile {
  id: number;
  firstName: string;
  lastName: string;
  email: string | null;
}

/** Fiche d'un client ; l'e-mail est absent pour un client joignable uniquement par téléphone. */
export interface ClientDetails {
  id: number;
  firstName: string;
  lastName: string;
  email: string | null;
  phoneNumber: string | null;
  birthDate: string | null;
  address: string | null;
  createdAt: string;
}

export type UpdateClientRequest = Pick<
  ClientDetails,
  'firstName' | 'lastName' | 'phoneNumber' | 'birthDate' | 'address'
>;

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

  get(id: number): Observable<ClientDetails> {
    return this.http.get<ClientDetails>(`/api/clients/${id}`);
  }

  /** Réservé aux admins. */
  update(id: number, request: UpdateClientRequest): Observable<ClientDetails> {
    return this.http.put<ClientDetails>(`/api/clients/${id}`, request);
  }

  /** Désactive définitivement et anonymise un client ; réservée aux admins. */
  anonymize(id: number): Observable<void> {
    return this.http.delete<void>(`/api/clients/${id}`);
  }

  /** 201 : profil créé. 200 : un client utilise déjà cet e-mail. */
  createProfile(request: CreateClientProfileRequest): Observable<HttpResponse<ClientProfile>> {
    return this.http.post<ClientProfile>('/api/clients', request, { observe: 'response' });
  }
}
