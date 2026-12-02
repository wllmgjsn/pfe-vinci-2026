import { Component, computed, inject, OnDestroy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Auth, Profil } from '../core/auth.service';
import { Store } from '../core/store';
import { injectUi, MomentPipe } from '../shared/ui';

/** UC12, UC22, UC33 : les non lues restent en évidence jusqu'à ce qu'on quitte la page. */
@Component({
  imports: [MomentPipe],
  template: `
    <h1>Notifications</h1>
    @for (n of notifs(); track n.id) {
      <article class="carte" [style.border-left]="n.lue ? null : '6px solid var(--lime)'">
        <div class="ligne entre">
          <h3>{{ n.titre }}</h3>
          <span class="discret">
            @if (!n.lue) {
              <span class="badge ok">Nouveau</span>
            }
            {{ n.date | moment }}
          </span>
        </div>
        <div>{{ n.message }}</div>
      </article>
    } @empty {
      <p>Aucune notification.</p>
    }
  `,
})
export class Notifications implements OnDestroy {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);
  private readonly userId = this.auth.user()?.id;

  protected readonly notifs = computed(() =>
    this.store
      .db()
      .notifs.filter((n) => n.userId === this.userId)
      .reverse(),
  );

  ngOnDestroy(): void {
    this.store.transaction((db) => {
      db.notifs.filter((n) => n.userId === this.userId).forEach((n) => (n.lue = true));
    });
  }
}

/** UC35. */ // Le composant est une information attachée à la classe juste en dessous
@Component({
  imports: [FormsModule],
  template: `
    <div class="etroit">
      <h1>Mon profil</h1>
      <form class="carte formulaire" (ngSubmit)="enregistrer()">
        <label>Prénom <input name="prenom" [(ngModel)]="p.prenom" /></label>
        <label>Nom <input name="nom" [(ngModel)]="p.nom" /></label>
        <!-- <label>Mail <input name="mail" type="email" [(ngModel)]="p.mail" /></label> -->
        <label
          >Date de naissance <input name="naissance" type="date" [(ngModel)]="p.dateNaissance"
        /></label>
        <label>Adresse <input name="adresse" [(ngModel)]="p.adresse" /></label>
        <button type="submit">Enregistrer</button>
      </form>
      <div class="carte formulaire">
        <button type="button" class="danger" (click)="supprimer()">Supprimer mon compte</button>
      </div>
    </div>
  `,
})
export class ProfilPage {
  private readonly auth = inject(Auth);
  private readonly ui = injectUi();
  protected p: Profil = this.copie();

  enregistrer(): void {
    this.ui.tenter(() => this.auth.modifierProfil(this.p), 'Profil mis à jour.');
  }

  supprimer(): void {
    console.log('Test');
  }

  private copie(): Profil {
    const u = this.auth.user()!;
    const { prenom, nom, mail, dateNaissance = '', adresse = '' } = u;
    return { prenom, nom, mail, dateNaissance, adresse };
  }
}
