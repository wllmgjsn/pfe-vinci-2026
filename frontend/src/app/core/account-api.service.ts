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

export interface RegisterAccountResponse {
  id: number;
  email: string;
  role: string;
}

@Injectable({ providedIn: 'root' })
export class AccountApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = 'http://localhost:5066/api';

  register(request: RegisterAccountRequest): Observable<RegisterAccountResponse> {
    return this.http.post<RegisterAccountResponse>(`${this.baseUrl}/auth/register`, request);
  }
}
