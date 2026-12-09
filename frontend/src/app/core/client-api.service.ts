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

/** Client profile. Email is absent for clients who can only be reached by phone. */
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

  /** Searches by first name, last name, or email. The backend limits results to 20. */
  search(query: string): Observable<ClientSearchResult[]> {
    return this.http.get<ClientSearchResult[]>('/api/clients', { params: { query } });
  }

  get(id: number): Observable<ClientDetails> {
    return this.http.get<ClientDetails>(`/api/clients/${id}`);
  }

  /** Available to admins only. */
  update(id: number, request: UpdateClientRequest): Observable<ClientDetails> {
    return this.http.put<ClientDetails>(`/api/clients/${id}`, request);
  }

  /** Permanently deactivates and anonymizes a client. Available to admins only. */
  anonymize(id: number): Observable<void> {
    return this.http.delete<void>(`/api/clients/${id}`);
  }

  /** A 201 response means the profile was created. A 200 response means a client already uses this email. */
  createProfile(request: CreateClientProfileRequest): Observable<HttpResponse<ClientProfile>> {
    return this.http.post<ClientProfile>('/api/clients', request, { observe: 'response' });
  }
}
