import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, timeout } from 'rxjs';
import { AccountApi, AccountSession, LoginRequest } from './account-api.service';

@Injectable({ providedIn: 'root' })
export class AccountSessionState {
  private readonly api = inject(AccountApi);
  private readonly current = signal<AccountSession | null>(null);
  private readonly checking = signal(true);
  private readonly changing = signal(false);

  readonly session = this.current.asReadonly();
  readonly checkingSession = this.checking.asReadonly();
  readonly pending = this.changing.asReadonly();

  constructor() {
    void this.restore();
  }

  private async restore(): Promise<void> {
    try {
      this.current.set(await firstValueFrom(this.api.session().pipe(timeout(5000))));
    } catch {
      this.current.set(null);
    } finally {
      this.checking.set(false);
    }
  }

  async login(request: LoginRequest): Promise<void> {
    this.changing.set(true);
    try {
      this.current.set(await firstValueFrom(this.api.login(request)));
    } finally {
      this.changing.set(false);
    }
  }

  async logout(): Promise<void> {
    this.changing.set(true);
    try {
      await firstValueFrom(this.api.logout());
      this.current.set(null);
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) throw error;
      this.current.set(null);
    } finally {
      this.changing.set(false);
    }
  }
}
