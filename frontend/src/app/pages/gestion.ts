/** Écrans réservés au gestionnaire. */
import { Component, computed, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Auth } from '../core/auth.service';
import { iso, JOURS, jourFerie, addDays } from '../core/dates';
import { Conge, Creneau } from '../core/models';
import { CAPACITE_DEFAUT, DUREE_MINUTES } from '../core/rules';
import { Schedule } from '../core/schedule.service';
import { Store } from '../core/store';
import { injectUi, JourPipe } from '../shared/ui';

/** UC13, UC14. */
@Component({
  imports: [FormsModule],
  template: `
    <h1>Horaire hebdomadaire</h1>
    <p class="discret">
      Les séances durent {{ duree }} minutes et sont générées automatiquement, hors congés et jours
      fériés.
    </p>

    @for (c of creneaux(); track c.id) {
      <div class="carte ligne entre">
        <span
          ><strong>{{ jours[c.jour - 1] }} à {{ c.heure }}</strong> · {{ c.capacite }} places</span
        >
        <span class="ligne">
          <button type="button" class="secondaire" (click)="modifier(c)">Modifier</button>
          <button type="button" class="danger" (click)="supprimer(c)">Supprimer</button>
        </span>
      </div>
    } @empty {
      <p>Aucun créneau.</p>
    }

    <h2>{{ id ? 'Modifier le créneau' : 'Nouveau créneau' }}</h2>
    <form class="carte ligne bas" (ngSubmit)="enregistrer()">
      <label>
        Jour
        <select name="jour" [(ngModel)]="jour">
          @for (j of jours; track j) {
            <option [ngValue]="$index + 1">{{ j }}</option>
          }
        </select>
      </label>
      <label>Heure <input name="heure" type="time" [(ngModel)]="heure" /></label>
      <label>Places <input name="capacite" type="number" min="1" [(ngModel)]="capacite" /></label>
      <button type="submit">Enregistrer</button>
      @if (id) {
        <button type="button" class="lien" (click)="vider()">Annuler</button>
      }
    </form>
  `,
})
export class GestionHoraire {
  private readonly store = inject(Store);
  private readonly schedule = inject(Schedule);
  private readonly ui = injectUi();

  protected readonly jours = JOURS;
  protected readonly duree = DUREE_MINUTES;
  protected id: string | null = null;
  protected jour = 1;
  protected heure = '18:30';
  protected capacite = CAPACITE_DEFAUT;

  protected readonly creneaux = computed(() =>
    [...this.store.db().creneaux].sort((a, b) => a.jour - b.jour || a.heure.localeCompare(b.heure)),
  );

  modifier(c: Creneau): void {
    ({ id: this.id, jour: this.jour, heure: this.heure, capacite: this.capacite } = c);
  }

  vider(): void {
    this.id = null;
    this.capacite = CAPACITE_DEFAUT;
  }

  enregistrer(): void {
    const ancien = this.store.db().creneaux.find((c) => c.id === this.id);
    const deplace = ancien && (ancien.jour !== this.jour || ancien.heure !== this.heure);
    if (
      deplace &&
      !this.ui.confirmer(
        'Changer le jour ou l’heure désinscrit et notifie les clients des séances à venir. Continuer ?',
      )
    ) {
      return;
    }
    const ok = this.ui.tenter(
      () => this.schedule.enregistrerCreneau(this.id, this.jour, this.heure, this.capacite),
      'Horaire mis à jour.',
    );
    if (ok) this.vider();
  }

  supprimer(c: Creneau): void {
    if (
      this.ui.confirmer(
        `Supprimer le créneau du ${JOURS[c.jour - 1]} à ${c.heure} ? Les inscrits seront notifiés.`,
      )
    ) {
      this.ui.tenter(() => this.schedule.supprimerCreneau(c.id), 'Créneau supprimé.');
      if (this.id === c.id) this.vider();
    }
  }
}

/** UC15, UC29, UC30. */
@Component({
  imports: [FormsModule, JourPipe],
  template: `
    <h1>Congés et fermetures</h1>

    @for (c of conges(); track c.id) {
      <div class="carte ligne entre">
        <span
          ><strong>{{ c.libelle }}</strong> · du {{ c.debut | jour }} au {{ c.fin | jour }}</span
        >
        <span class="ligne">
          <button type="button" class="secondaire" (click)="modifier(c)">Modifier</button>
          <button type="button" class="danger" (click)="supprimer(c)">Supprimer</button>
        </span>
      </div>
    } @empty {
      <p>Aucun congé encodé.</p>
    }

    <h2>{{ id ? 'Modifier le congé' : 'Nouveau congé' }}</h2>
    <form class="carte ligne bas" (ngSubmit)="enregistrer()">
      <label
        >Libellé <input name="libelle" placeholder="e.g Vacances de Noël" [(ngModel)]="libelle"
      /></label>
      <label>Du <input name="debut" type="date" [(ngModel)]="debut" /></label>
      <label>Au <input name="fin" type="date" [(ngModel)]="fin" /></label>
      <button type="submit">Enregistrer</button>
      @if (id) {
        <button type="button" class="lien" (click)="vider()">Annuler</button>
      }
    </form>
    <p class="discret">
      Les inscrits sont désinscrits et notifiés. Les abonnements se prolongent à la main depuis la
      fiche client.
    </p>

    <h2>Prochains jours fériés (fermés automatiquement)</h2>
    <ul>
      @for (f of feries; track f.date) {
        <li>{{ f.date | jour }} — {{ f.nom }}</li>
      }
    </ul>
  `,
})
export class Conges {
  private readonly store = inject(Store);
  private readonly schedule = inject(Schedule);
  private readonly ui = injectUi();

  protected id: string | null = null;
  protected libelle = '';
  protected debut = '';
  protected fin = '';

  protected readonly conges = computed(() =>
    [...this.store.db().conges].sort((a, b) => a.debut.localeCompare(b.debut)),
  );

  protected readonly feries = Array.from({ length: 366 }, (_, i) =>
    addDays(iso(this.store.now()), i),
  )
    .flatMap((date) => {
      const nom = jourFerie(date);
      return nom ? [{ date, nom }] : [];
    })
    .slice(0, 5);

  modifier(c: Conge): void {
    ({ id: this.id, libelle: this.libelle, debut: this.debut, fin: this.fin } = c);
  }

  vider(): void {
    this.id = null;
    this.libelle = this.debut = this.fin = '';
  }

  enregistrer(): void {
    const fin = this.fin || this.debut;
    const ok = this.ui.tenter(() => {
      const n = this.id
        ? this.schedule.modifierConge(this.id, this.debut, fin, this.libelle)
        : this.schedule.ajouterConge(this.debut, fin, this.libelle);
      this.ui.afficher(`Congé enregistré. ${n} inscription(s) annulée(s).`);
    });
    if (ok) this.vider();
  }

  supprimer(c: Conge): void {
    if (this.ui.confirmer(`Supprimer « ${c.libelle} » et rouvrir les séances à venir ?`)) {
      this.ui.tenter(() => this.schedule.supprimerConge(c.id), 'Congé supprimé.');
      if (this.id === c.id) this.vider();
    }
  }
}

/** UC25. */
@Component({
  imports: [FormsModule],
  template: `
    <h1>Comptes étudiants</h1>
    @for (u of etudiants(); track u.id) {
      <div class="carte ligne entre">
        <span>
          <strong>{{ u.prenom }} {{ u.nom }} </strong> <span class="discret">{{ u.mail }} </span>
          <span class="badge" [class.ok]="u.actif" [class.non]="!u.actif">{{
            u.actif ? 'Actif' : 'Désactivé'
          }}</span>
        </span>
        <button type="button" [class.danger]="u.actif" (click)="basculer(u.id, !u.actif)">
          {{ u.actif ? 'Désactiver' : 'Réactiver' }}
        </button>
      </div>
    }

    <h2>Nouveau compte étudiant</h2>
    <form class="carte ligne bas" (ngSubmit)="creer()">
      <label>Prénom <input name="prenom" [(ngModel)]="prenom" /></label>
      <label>Nom <input name="nom" [(ngModel)]="nom" /></label>
      <label>Mail <input name="mail" type="email" [(ngModel)]="mail" /></label>
      <button type="submit">Créer</button>
    </form>
  `,
})
export class Etudiants {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);
  private readonly ui = injectUi();

  protected prenom = '';
  protected nom = '';
  protected mail = '';
  protected readonly etudiants = computed(() =>
    this.store.db().users.filter((u) => u.role === 'etudiant'),
  );

  creer(): void {
    const ok = this.ui.tenter(
      () => this.auth.creerEtudiant(this.prenom, this.nom, this.mail),
      'Compte créé. Un mail permet de choisir le mot de passe.',
    );
    if (ok) this.prenom = this.nom = this.mail = '';
  }

  basculer(id: string, actif: boolean): void {
    this.ui.tenter(
      () => this.auth.activerEtudiant(id, actif),
      actif ? 'Compte réactivé.' : 'Compte désactivé.',
    );
  }
}
