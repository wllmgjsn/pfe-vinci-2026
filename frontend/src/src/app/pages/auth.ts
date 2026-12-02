import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Auth } from '../core/auth.service';
import { MOT_DE_PASSE_DEMO } from '../core/seed';
import { Store } from '../core/store';
import { injectUi } from '../shared/ui';

/** UC02. */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
    <div class="etroit">
      <h1>Se connecter</h1>
      <form class="carte formulaire" (ngSubmit)="valider()">
        <label
          >Mail <input name="mail" type="email" autocomplete="username" [(ngModel)]="mail"
        /></label>
        <label>
          Mot de passe
          <input name="mdp" type="password" autocomplete="current-password" [(ngModel)]="mdp" />
        </label>
        <button type="submit">Se connecter</button>
        <div class="ligne entre">
          <a routerLink="/inscription">Créer un compte</a>
          <a routerLink="/mot-de-passe">Mot de passe oublié ?</a>
        </div>
      </form>

      <div class="demo">
        <h3>Comptes de démonstration</h3>
        <p class="discret">Mot de passe : {{ motDePasseDemo }}</p>
        <div class="ligne">
          @for (c of comptes; track c.mail) {
            <button type="button" class="secondaire" (click)="demo(c.mail)">{{ c.nom }}</button>
          }
        </div>
        <p>
          <button type="button" class="lien" (click)="reinitialiser()">
            Réinitialiser les données
          </button>
        </p>
      </div>
    </div>
  `,
})
export class Connexion {
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);
  private readonly store = inject(Store);
  private readonly ui = injectUi();

  readonly retour = input<string>();
  protected mail = '';
  protected mdp = '';
  protected readonly motDePasseDemo = MOT_DE_PASSE_DEMO;
  protected readonly comptes = [
    { nom: 'Client', mail: 'client@demo.be' },
    { nom: 'Étudiant', mail: 'etudiant@demo.be' },
    { nom: 'Gestionnaire', mail: 'gestionnaire@demo.be' },
  ];

  valider(): void {
    if (this.ui.tenter(() => this.auth.connecter(this.mail, this.mdp))) {
      void this.router.navigateByUrl(this.retour() ?? this.auth.accueil());
    }
  }

  demo(mail: string): void {
    this.mail = mail;
    this.mdp = MOT_DE_PASSE_DEMO;
    this.valider();
  }

  reinitialiser(): void {
    this.store.reinitialiser();
    this.ui.afficher('Données de démonstration réinitialisées.');
  }
}

/** UC01. */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
    <div class="etroit">
      <h1>Créer un compte</h1>
      <form class="carte formulaire" (ngSubmit)="valider()">
        <label
          >Prénom <input name="prenom" autocomplete="given-name" required [(ngModel)]="p.prenom"
        /></label>
        <label
          >Nom <input name="nom" autocomplete="family-name" required [(ngModel)]="p.nom"
        /></label>
        <label
          >Date de naissance
          <input name="naissance" type="date" required [(ngModel)]="p.dateNaissance"
        /></label>
        <label
          >Adresse
          <input name="adresse" autocomplete="street-address" required [(ngModel)]="p.adresse"
        /></label>
        <label
          >Mail <input name="mail" type="email" autocomplete="email" required [(ngModel)]="p.mail"
        /></label>
        <label>
          Mot de passe (8 caractères minimum)
          <input
            name="mdp"
            type="password"
            autocomplete="new-password"
            required
            [(ngModel)]="mdp"
          />
        </label>
        <button type="submit">Créer mon compte</button>
        <a routerLink="/connexion">J’ai déjà un compte</a>
      </form>
    </div>
  `,
})
export class Inscription {
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);
  private readonly ui = injectUi();
  protected p = { prenom: '', nom: '', mail: '', dateNaissance: '', adresse: '' };
  protected mdp = '';

  valider(): void {
    const p = this.p;
    if (!p.dateNaissance || !p.adresse.trim()) {
      this.ui.afficher('La date de naissance et l’adresse sont obligatoires.', true);
      return;
    }
    if (this.ui.tenter(() => this.auth.creerCompte(p, this.mdp), 'Bienvenue !')) {
      void this.router.navigateByUrl('/horaire');
    }
  }
}

/** UC36, et choix du premier mot de passe (UC23, UC25). */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
    <div class="etroit">
      @if (jeton()) {
        <h1>Choisir un mot de passe</h1>
        <form class="carte formulaire" (ngSubmit)="choisir()">
          <label>
            Nouveau mot de passe (8 caractères minimum)
            <input name="mdp" type="password" autocomplete="new-password" [(ngModel)]="mdp" />
          </label>
          <button type="submit">Enregistrer</button>
        </form>
      } @else {
        <h1>Mot de passe oublié</h1>
        <form class="carte formulaire" (ngSubmit)="demander()">
          <label>Mail <input name="mail" type="email" [(ngModel)]="mail" /></label>
          <button type="submit">Recevoir un lien</button>
          <a routerLink="/connexion">Retour à la connexion</a>
        </form>

        <div class="demo">
          <h3>Boîte mail de démonstration</h3>
          <p class="discret">Aucun mail n’est réellement envoyé. Les liens apparaissent ici.</p>
          @for (m of mails(); track m.id) {
            <p>
              <strong>{{ m.sujet }}</strong><br />
              <span class="discret">à {{ m.a }}</span
              ><br />
              <a routerLink="/mot-de-passe" [queryParams]="{ jeton: m.lien }">Ouvrir le lien</a>
            </p>
          } @empty {
            <p class="discret">Aucun message.</p>
          }
        </div>
      }
    </div>
  `,
})
export class MotDePasse {
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);
  private readonly store = inject(Store);
  private readonly ui = injectUi();

  readonly jeton = input<string>();
  protected mail = '';
  protected mdp = '';
  private readonly valides = signal(0);
  protected readonly mails = computed(() => {
    this.valides();
    const db = this.store.db();
    return db.mails.filter((m) => m.lien && db.jetons.some((j) => j.jeton === m.lien)).reverse();
  });

  demander(): void {
    this.ui.tenter(
      () => this.auth.demanderReinitialisation(this.mail),
      'Si ce mail est connu, un lien vient d’être envoyé.',
    );
  }

  choisir(): void {
    const ok = this.ui.tenter(
      () => this.auth.choisirMotDePasse(this.jeton()!, this.mdp),
      'Mot de passe enregistré, vous pouvez vous connecter.',
    );
    if (ok) void this.router.navigateByUrl('/connexion');
  }
}
