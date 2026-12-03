import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export interface RegisterAccountRequest {
  firstName: string;
  lastName: string;
  email: string;
  birthDate: string;
  address: string;
  password: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface AccountSession {
  firstName: string;
  role: string;
}

export interface RegisterAccountResponse {
  id: number;
  email: string;
  role: string;
}

@Injectable({ providedIn: 'root' })
export class AccountApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/auth';

  register(request: RegisterAccountRequest): Observable<RegisterAccountResponse> {
    return this.http.post<RegisterAccountResponse>(`${this.baseUrl}/register`, request);
  }

  login(request: LoginRequest): Observable<AccountSession> {
    return this.http.post<AccountSession>(`${this.baseUrl}/login`, request);
  }

  session(): Observable<AccountSession> {
    return this.http.get<AccountSession>(`${this.baseUrl}/session`);
  }

  logout(): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/logout`, {});
  }
}
