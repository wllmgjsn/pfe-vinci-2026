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

@Injectable({ providedIn: 'root' })
export class ClientApi {
  private readonly http = inject(HttpClient);

  /** 201 : profil créé. 200 : un client utilise déjà cet e-mail. */
  createProfile(request: CreateClientProfileRequest): Observable<HttpResponse<ClientProfile>> {
    return this.http.post<ClientProfile>('/api/clients', request, { observe: 'response' });
  }
}
