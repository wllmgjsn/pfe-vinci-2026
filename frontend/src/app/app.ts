import { Component, computed, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Auth } from './core/auth.service';
import { Store } from './core/store';
import { Ui } from './shared/ui';

interface Lien {
  url: string;
  texte: string;
}

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  protected readonly auth = inject(Auth);
  protected readonly ui = inject(Ui);
  private readonly store = inject(Store);
  private readonly router = inject(Router);

  protected readonly liens = computed<Lien[]>(() => {
    const l = (url: string, texte: string): Lien => ({ url, texte });
    switch (this.auth.role()) {
      case 'client':
        return [
          l('/horaire', 'Horaire'),
          l('/formules', 'Formules'),
          l('/reservations', 'Mes séances'),
        ];
      case 'etudiant':
      case 'gestionnaire': {
        const equipe = [
          l('/equipe/seances', 'Séances'),
          l('/equipe/clients', 'Clients'),
          l('/equipe/paiements', 'Paiements'),
          l('/formules', 'Formules'),
        ];
        return this.auth.a('gestionnaire')
          ? [
              ...equipe,
              l('/gestion/horaire', 'Horaire'),
              l('/gestion/conges', 'Congés'),
              l('/gestion/etudiants', 'Étudiants'),
            ]
          : equipe;
      }
      default:
        return [];
    }
  });

  protected readonly nonLues = computed(
    () => this.store.db().notifs.filter((n) => n.userId === this.auth.user()?.id && !n.lue).length,
  );

  deconnecter(): void {
    this.auth.deconnecter();
    void this.router.navigateByUrl('/connexion');
  }
}
