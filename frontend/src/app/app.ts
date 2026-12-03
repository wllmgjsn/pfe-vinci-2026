import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AccountSessionState } from './core/account-session.service';

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  protected readonly account = inject(AccountSessionState);
  protected readonly logoutError = signal('');
  private readonly router = inject(Router);

  protected async logout(): Promise<void> {
    if (this.account.pending()) return;

    this.logoutError.set('');
    try {
      await this.account.logout();
      await this.router.navigateByUrl('/connexion');
    } catch {
      this.logoutError.set('La déconnexion a échoué. Réessaie dans un instant.');
    }
  }
}
