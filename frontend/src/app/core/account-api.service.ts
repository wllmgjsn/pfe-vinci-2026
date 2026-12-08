import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';

export interface RegisterAccountRequest {
  firstName: string;
  lastName: string;
  email: string;
  phoneNumber: string;
  birthDate: string;
  address: string;
  password: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface PasswordResetRequest {
  email: string;
}

export interface ConfirmPasswordResetRequest {
  token: string;
  password: string;
  confirmPassword: string;
}

export interface AccountSession {
  id: number;
  firstName: string;
  role: string;
  mustChangePassword: boolean;
}

export interface AccountProfile {
  firstName: string;
  lastName: string;
  email: string;
  phoneNumber: string | null;
  birthDate: string | null;
  address: string | null;
  createdAt: string;
}

export type UpdateAccountProfileRequest = Pick<
  AccountProfile,
  'firstName' | 'lastName' | 'phoneNumber' | 'birthDate' | 'address'
>;

export interface RegisterAccountResponse {
  id: number;
  email: string;
  role: string;
}

@Injectable({ providedIn: 'root' })
export class AccountApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/auth';
  private readonly currentSession = signal<AccountSession | null>(null);

  /** Session connue, mise à jour par les appels ci-dessous. */
  readonly current = this.currentSession.asReadonly();

  register(request: RegisterAccountRequest): Observable<RegisterAccountResponse> {
    return this.http.post<RegisterAccountResponse>(`${this.baseUrl}/register`, request);
  }

  requestPasswordReset(request: PasswordResetRequest): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${this.baseUrl}/password-reset/request`, request);
  }

  confirmPasswordReset(request: ConfirmPasswordResetRequest): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/password-reset/confirm`, request);
  }

  login(request: LoginRequest): Observable<AccountSession> {
    return this.http.post<AccountSession>(`${this.baseUrl}/login`, request)
      .pipe(tap((session) => this.currentSession.set(session)));
  }

  changeTemporaryPassword(newPassword: string): Observable<AccountSession> {
    return this.http.post<AccountSession>(`${this.baseUrl}/change-temporary-password`, { newPassword })
      .pipe(tap((session) => this.currentSession.set(session)));
  }

  session(): Observable<AccountSession> {
    return this.http.get<AccountSession>(`${this.baseUrl}/session`).pipe(tap({
      next: (session) => this.currentSession.set(session),
      error: (error) => this.forgetIfUnauthorized(error),
    }));
  }

  profile(): Observable<AccountProfile> {
    return this.http.get<AccountProfile>('/api/account/profile')
      .pipe(tap({ error: (error) => this.forgetIfUnauthorized(error) }));
  }

  updateProfile(request: UpdateAccountProfileRequest): Observable<AccountProfile> {
    return this.http.put<AccountProfile>('/api/account/profile', request).pipe(tap({
      // Le prénom affiché dans l'en-tête vient de la session.
      next: ({ firstName }) =>
        this.currentSession.update((session) => session && { ...session, firstName }),
      error: (error) => this.forgetIfUnauthorized(error),
    }));
  }

  /** La session reste affichée jusqu'à l'appel de `forgetSession`, une fois la page changée. */
  logout(): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/logout`, {})
      .pipe(tap({ error: (error) => this.forgetIfUnauthorized(error) }));
  }

  forgetSession(): void {
    this.currentSession.set(null);
  }

  private forgetIfUnauthorized(error: HttpErrorResponse): void {
    if (error.status === 401) this.currentSession.set(null);
  }
}
