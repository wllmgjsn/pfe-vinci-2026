import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AccountApi } from '../core/account-api.service';

@Component({
  imports: [FormsModule, RouterLink],
  templateUrl: './request-password-reset.html',
  host: { class: 'account-card' },
})
export class RequestPasswordReset {
  private readonly accountApi = inject(AccountApi);

  protected email = '';
  protected readonly pending = signal(false);
  protected readonly message = signal('');
  protected readonly isError = signal(false);

  protected requestReset(): void {
    if (this.pending()) return;

    this.pending.set(true);
    this.message.set('');
    this.accountApi.requestPasswordReset({ email: this.email }).subscribe({
      next: ({ message }) => {
        this.message.set(message);
        this.isError.set(false);
        this.pending.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.message.set(
          error.status === 429
            ? 'Trop de demandes. Réessayez dans quelques minutes.'
            : 'La demande n’a pas pu être traitée. Réessayez dans un instant.',
        );
        this.isError.set(true);
        this.pending.set(false);
      },
    });
  }
}
