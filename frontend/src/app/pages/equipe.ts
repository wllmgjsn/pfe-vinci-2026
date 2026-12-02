/** Interface de l'équipe : étudiant (accueil) et gestionnaire. */
import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Auth } from '../core/auth.service';
import { Booking, libelleSeance, ModeAjout } from '../core/booking.service';
import { addDays, iso } from '../core/dates';
import { Abonnement, Db, User } from '../core/models';
import {
  debutSeance,
  finSeance,
  inscrits,
  placesRestantes,
  PRIX_SEANCE_UNIQUE,
  SEUIL_ANNULATION_SEANCE,
  seancesRestantes,
  statutAbonnement,
} from '../core/rules';
import { Schedule } from '../core/schedule.service';
import { Store } from '../core/store';
import { Subscriptions } from '../core/subscription.service';
import { injectUi, JourPipe, LibellePipe } from '../shared/ui';

/** UC31. */
export function chercher(db: Db, texte: string): User[] {
  const q = texte.trim().toLowerCase();
  return db.users
    .filter((u) => u.role === 'client')
    .filter((u) => `${u.prenom} ${u.nom} ${u.prenom} ${u.mail}`.toLowerCase().includes(q))
    .sort((a, b) => a.nom.localeCompare(b.nom));
}

const nomComplet = (db: Db, id: string) => {
  const u = db.users.find((u) => u.id === id);
  return u ? `${u.prenom} ${u.nom}` : '?';
};

@Component({
  imports: [JourPipe, RouterLink],
  template: `
    <h1>Séances</h1>
    <div class="ligne entre">
      <button type="button" class="secondaire" (click)="decaler(-7)">← 7 jours plus tôt</button>
      <button type="button" class="secondaire" (click)="decalage.set(0)">Aujourd’hui</button>
      <button type="button" class="secondaire" (click)="decaler(7)">7 jours plus tard →</button>
    </div>
    <br>
    @for (l of lignes(); track l.s.id) {
      <a class="carte ligne entre" [routerLink]="['/equipe/seances', l.s.id]">
        <strong>{{ l.s.date | jour }} à {{ l.s.heure }}</strong>
        <span class="ligne">
          @if (l.s.date === today) {
            <span class="badge attention">Aujourd’hui</span>
          }
          @if (l.s.statut !== 'prevue') {
            <span class="badge non">{{ l.s.statut === 'conge' ? 'Congé' : 'Annulée' }}</span>
          } @else {
            @if (l.peu) {
              <span class="badge attention">Peu d’inscrits</span>
            }
            <span class="badge" [class.non]="l.places === 0"
              >{{ l.nombre }} / {{ l.s.capacite }} inscrits</span
            >
          }
        </span>
      </a>
    } @empty {
      <p>Aucune séance sur cette période.</p>
    }
  `,
  styles: `
    a.carte {
      color: inherit;
      text-decoration: none;
    }
    a.carte:hover {
      border-color: var(--petrole);
    }
  `,
})
export class Seances {
  private readonly store = inject(Store);
  protected readonly today = iso(this.store.now());
  protected readonly decalage = signal(0);

  protected readonly lignes = computed(() => {
    const db = this.store.db();
    const debut = addDays(this.today, this.decalage());
    const fin = addDays(debut, 6);
    return db.seances
      .filter((s) => s.date >= debut && s.date <= fin && s.statut !== 'supprimee')
      .sort((a, b) => debutSeance(a).getTime() - debutSeance(b).getTime())
      .map((s) => {
        const nombre = inscrits(db, s.id).length;
        return {
          s,
          nombre,
          places: placesRestantes(db, s),
          peu: debutSeance(s) > this.store.now() && nombre <= SEUIL_ANNULATION_SEANCE,
        };
      });
  });

  decaler(jours: number): void {
    this.decalage.update((d) => d + jours);
  }
}

/** UC14, UC16, UC17, UC18, UC19, UC24. */
@Component({
  imports: [FormsModule, JourPipe, LibellePipe, RouterLink],
  template: `
    <a routerLink="/equipe/seances">← Séances</a>
    @if (seance(); as s) {
      <h1>{{ s.date | jour }} à {{ s.heure }}</h1>
      @if (s.statut !== 'prevue') {
        <p class="badge non">
          {{ s.statut === 'conge' ? 'Congé' : 'Annulée' }} {{ s.motifAnnulation }}
        </p>
      } @else {
        <p>
          <strong>{{ places() }}</strong> place(s) restante(s) sur {{ s.capacite }}.
        </p>

        <div class="defilement">
          <table>
            <thead>
              <tr>
                @if (appel()) {
                  <th>Présent</th>
                }
                <th>Nom</th>
                <th>Abonnement</th>
                <th>Paiement</th>
                <th>Statut</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              @for (l of participants(); track l.r.id) {
                <tr>
                  @if (appel()) {
                    <td>
                      <input
                        type="checkbox"
                        [attr.aria-label]="l.nom + ' présent'"
                        [checked]="presents().includes(l.r.id)"
                        (change)="pointer(l.r.id)"
                      />
                    </td>
                  }
                  <td>
                    <a [routerLink]="['/equipe/clients', l.r.clientId]">{{ l.nom }}</a>
                  </td>
                  <td>{{ l.abo?.nom ?? 'Sans débit' }}</td>
                  <td>
                    @if (l.abo) {
                      <span class="badge" [class.ok]="l.abo.paye" [class.attention]="!l.abo.paye">
                        {{ l.abo.paye ? 'Payé' : 'À payer' }}
                      </span>
                    }
                  </td>
                  <td>{{ l.r.statut | libelle }}</td>
                  <td>
                    @if (gestionnaire && l.r.statut === 'inscrit') {
                      <button type="button" class="danger" (click)="retirer(l.r.id, l.nom)">
                        Retirer
                      </button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="6">Aucun inscrit.</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (appel()) {
          <p>
            <button type="button" class="accent" (click)="validerPresences()">
              Valider les présences
            </button>
          </p>
        }

        @if (gestionnaire || ouverte()) {
          <h2>Ajouter un client</h2>
          <div class="carte formulaire">
            <label>
              Rechercher (nom, prénom, mail)
              <input [ngModel]="recherche()" (ngModelChange)="recherche.set($event)" />
            </label>
            @for (c of resultats(); track c.id) {
              <div class="ligne entre">
                <span
                  >{{ c.prenom }} {{ c.nom }} <span class="discret">{{ c.mail }}</span></span
                >
                <button type="button" (click)="ajouter(c)">Ajouter</button>
              </div>
            }
          </div>
        }

        @if (gestionnaire) {
          <h2>Gérer la séance</h2>
          <div class="carte formulaire">
            <div class="ligne bas">
              <label>Capacité <input type="number" min="1" [(ngModel)]="capacite" /></label>
              <button type="button" class="secondaire" (click)="fixerCapacite()">
                Enregistrer
              </button>
            </div>
            @if (future()) {
              <div class="ligne bas">
                <label>
                  Motif d’annulation
                  <input list="motifs" [(ngModel)]="motif" />
                </label>
                <datalist id="motifs">
                  <option value="Coach malade"></option>
                  <option value="Problème de chlore"></option>
                  <option value="Trop peu de participants"></option>
                </datalist>
                <button type="button" class="danger" (click)="annuler()">Annuler la séance</button>
              </div>
            }
          </div>
        }
      }
    } @else {
      <p>Séance introuvable.</p>
    }
  `,
})
export class SeanceDetail {
  private readonly store = inject(Store);
  private readonly booking = inject(Booking);
  private readonly schedule = inject(Schedule);
  private readonly ui = injectUi();
  protected readonly gestionnaire = inject(Auth).a('gestionnaire');

  readonly id = input.required<string>();
  protected readonly recherche = signal('');
  protected motif = '';

  protected readonly seance = computed(() =>
    this.store.db().seances.find((s) => s.id === this.id()),
  );
  protected capacite = 0;
  protected readonly places = computed(() => placesRestantes(this.store.db(), this.seance()!));
  protected readonly future = computed(() => debutSeance(this.seance()!) > this.store.now());
  protected readonly ouverte = computed(() => finSeance(this.seance()!) > this.store.now());
  /** Les présences se prennent à partir du jour de la séance. */
  protected readonly appel = computed(() => this.seance()!.date <= iso(this.store.now()));

  protected readonly participants = computed(() => {
    const db = this.store.db();
    return inscrits(db, this.id()).map((r) => ({
      r,
      nom: nomComplet(db, r.clientId),
      abo: db.abonnements.find((a) => a.id === r.abonnementId),
    }));
  });

  /** Les cases cochées mais pas encore validées survivent à l'ajout d'un client. */
  protected readonly presents = linkedSignal<{ id: string; present: boolean }[], string[]>({
    source: () =>
      this.participants().map((l) => ({ id: l.r.id, present: l.r.statut === 'present' })),
    computation: (lignes, avant) => {
      const connus = new Set(avant?.source.map((l) => l.id));
      return lignes
        .filter((l) => (connus.has(l.id) ? avant!.value.includes(l.id) : l.present))
        .map((l) => l.id);
    },
  });

  protected readonly resultats = computed(() => {
    if (this.recherche().trim().length < 2) return [];
    const deja = new Set(this.participants().map((l) => l.r.clientId));
    return chercher(this.store.db(), this.recherche())
      .filter((u) => !deja.has(u.id))
      .slice(0, 6);
  });

  ngOnInit(): void {
    this.capacite = this.seance()?.capacite ?? 0;
  }

  pointer(id: string): void {
    this.presents.update((p) => (p.includes(id) ? p.filter((x) => x !== id) : [...p, id]));
  }

  validerPresences(): void {
    this.ui.tenter(
      () => this.booking.enregistrerPresences(this.id(), this.presents()),
      'Présences enregistrées.',
    );
  }

  ajouter(client: User): void {
    this.ui.tenter(() => {
      const c = this.booking.controlerAjout(this.id(), client.id);
      const avertissements: string[] = [];
      if (c.complet) avertissements.push('La séance est complète.');
      if (c.ferme) avertissements.push('La séance est terminée.');

      if (!this.gestionnaire && (c.complet || c.ferme)) {
        this.ui.afficher(avertissements.join(' '), true);
        return;
      }

      let mode: ModeAjout = 'abonnement';
      if (!c.abonnement) {
        const unique = this.ui.confirmer(
          `${client.prenom} n’a pas d’abonnement valide. Enregistrer une séance unique à ${PRIX_SEANCE_UNIQUE} € (à payer) ?`,
        );
        if (unique) mode = 'unique';
        else if (this.gestionnaire && this.ui.confirmer('Ajouter quand même, sans débit ?'))
          mode = 'sans-debit';
        else return;
      }
      if (
        avertissements.length &&
        !this.ui.confirmer(`${avertissements.join(' ')} Ajouter quand même ?`)
      ) {
        return;
      }
      this.booking.ajouterClient(this.id(), client.id, mode);
      this.recherche.set('');
      this.ui.afficher(`${client.prenom} ${client.nom} est inscrit.`);
    });
  }

  retirer(reservationId: string, nom: string): void {
    if (this.ui.confirmer(`Retirer ${nom} de la séance ?`)) {
      this.ui.tenter(() => this.booking.retirer(reservationId), `${nom} a été retiré et notifié.`);
    }
  }

  fixerCapacite(): void {
    this.ui.tenter(
      () => this.schedule.fixerCapacite(this.id(), this.capacite),
      'Capacité mise à jour.',
    );
  }

  annuler(): void {
    const s = this.seance()!;
    if (
      this.ui.confirmer(`Annuler la séance du ${libelleSeance(s)} et désinscrire tout le monde ?`)
    ) {
      this.ui.tenter(
        () => this.schedule.annulerSeance(s.id, this.motif),
        'Séance annulée, participants notifiés.',
      );
    }
  }
}

/** UC23, UC31. */
@Component({
  imports: [FormsModule, RouterLink],
  template: `
    <h1>Clients</h1>
    <label>
      Rechercher (nom, prénom, mail)
      <input type="search" [ngModel]="recherche()" (ngModelChange)="recherche.set($event)" />
    </label>
    <p></p>
    @for (c of resultats(); track c.id) {
      <div class="carte ligne entre">
        <span
          ><strong>{{ c.prenom }} {{ c.nom }} </strong>
          <span class="discret">{{ c.mail }}</span></span
        >
        <a class="bouton secondaire" [routerLink]="['/equipe/clients', c.id]">Ouvrir la fiche</a>
      </div>
    } @empty {
      <p>Aucun client trouvé.</p>
    }

    <h2>Nouveau client</h2>
    <form class="carte formulaire" (ngSubmit)="creer()">
      <div class="grille">
        <label>Prénom <input name="prenom" [(ngModel)]="p.prenom" /></label>
        <label>Nom <input name="nom" [(ngModel)]="p.nom" /></label>
        <label
          >Date de naissance <input name="naissance" type="date" [(ngModel)]="p.dateNaissance"
        /></label>
        <label>Adresse <input name="adresse" [(ngModel)]="p.adresse" /></label>
        <label>Mail <input name="mail" type="email" [(ngModel)]="p.mail" /></label>
      </div>
      <button type="submit">Créer le profil</button>
    </form>
  `,
})
export class Clients {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);
  private readonly router = inject(Router);
  private readonly ui = injectUi();

  protected readonly recherche = signal('');
  protected readonly resultats = computed(() => chercher(this.store.db(), this.recherche()));
  protected p = { prenom: '', nom: '', mail: '', dateNaissance: '', adresse: '' };

  creer(): void {
    this.ui.tenter(() => {
      const { id, existant } = this.auth.creerProfilClient(this.p);
      this.ui.afficher(
        existant
          ? 'Ce mail existe déjà : voici la fiche du client.'
          : 'Profil créé. Un mail permet au client de choisir son mot de passe.',
      );
      void this.router.navigate(['/equipe/clients', id]);
    });
  }
}

/** UC20, UC21, UC32. */
@Component({
  imports: [FormsModule, JourPipe, LibellePipe, RouterLink],
  template: `
    <a routerLink="/equipe/clients">← Clients</a>
    @if (client(); as c) {
      <h1>{{ c.prenom }} {{ c.nom }}</h1>
      <p class="discret">{{ c.mail }}{{ c.adresse ? ' · ' + c.adresse : '' }}</p>

      <h2>Abonnements</h2>
      @for (x of abonnements(); track x.a.id) {
        <div class="carte">
          <div class="ligne entre">
            <h3>{{ x.a.nom }}</h3>
            <span
              class="badge"
              [class.ok]="x.statut === 'actif'"
              [class.attention]="x.statut === 'attente'"
            >
              {{ x.statut | libelle }}
            </span>
          </div>
          <div>
            {{ x.restantes }} / {{ x.a.seances }} séance(s) restante(s) · du
            {{ x.a.debut | jour }} au
            {{ x.a.fin | jour }}
          </div>
          @for (e of x.a.extensions; track e.date) {
            <div class="discret">Prolongé jusqu’au {{ e.nouvelleFin | jour }} : {{ e.motif }}</div>
          }
          <div class="ligne">
            @if (x.statut === 'attente') {
              <button type="button" class="accent" (click)="valider(x.a)">
                Valider le paiement ({{ x.a.prix }} €)
              </button>
            }
            @if (gestionnaire && x.statut !== 'annule') {
              <button type="button" class="secondaire" (click)="ouvrirExtension(x.a)">
                Prolonger
              </button>
            }
          </div>
          @if (extension() === x.a.id) {
            <form class="ligne bas" (ngSubmit)="etendre(x.a)">
              <label>Nouvelle date de fin <input name="fin" type="date" [(ngModel)]="fin" /></label>
              <button type="button" class="secondaire" (click)="ajouterJours(7)">
                + 1 semaine
              </button>
              <label
                >Motif <input name="motif" placeholder="maladie, congés…" [(ngModel)]="motif"
              /></label>
              <button type="submit">Confirmer</button>
            </form>
          }
        </div>
      } @empty {
        <p>Aucun abonnement.</p>
      }

      <h2>Vente au comptoir (payée en cash)</h2>
      <div class="carte ligne bas">
        <label>
          Formule
          <select [(ngModel)]="formule">
            @for (f of store.db().formules; track f.id) {
              <option [value]="f.id">{{ f.nom }} — {{ f.prix }} €</option>
            }
          </select>
        </label>
        <button type="button" (click)="vendre()">Créer et valider</button>
      </div>
    } @else {
      <p>Client introuvable.</p>
    }
  `,
})
export class ClientDetail {
  protected readonly store = inject(Store);
  private readonly subscriptions = inject(Subscriptions);
  private readonly ui = injectUi();
  protected readonly gestionnaire = inject(Auth).a('gestionnaire');

  readonly id = input.required<string>();
  protected readonly extension = signal<string | null>(null);
  protected fin = '';
  protected motif = '';
  protected formule = 'f10';

  protected readonly client = computed(() =>
    this.store.db().users.find((u) => u.id === this.id() && u.role === 'client'),
  );

  protected readonly abonnements = computed(() => {
    const db = this.store.db();
    return db.abonnements
      .filter((a) => a.clientId === this.id())
      .map((a) => ({
        a,
        statut: statutAbonnement(db, a, this.store.now()),
        restantes: seancesRestantes(db, a),
      }))
      .sort((x, y) => y.a.debut.localeCompare(x.a.debut));
  });

  valider(a: Abonnement): void {
    if (this.ui.confirmer(`Paiement de ${a.prix} € bien reçu ?`)) {
      this.ui.tenter(() => this.subscriptions.validerCash(a.id), 'Paiement validé.');
    }
  }

  ouvrirExtension(a: Abonnement): void {
    this.extension.set(a.id);
    this.fin = a.fin;
    this.motif = '';
  }

  ajouterJours(n: number): void {
    this.fin = addDays(this.fin, n);
  }

  etendre(a: Abonnement): void {
    if (
      this.ui.tenter(
        () => this.subscriptions.etendre(a.id, this.fin, this.motif),
        'Abonnement prolongé.',
      )
    ) {
      this.extension.set(null);
    }
  }

  vendre(): void {
    this.ui.tenter(
      () => this.subscriptions.vendreAuComptoir(this.id(), this.formule),
      'Abonnement créé et payé.',
    );
  }
}

/** UC21. */
@Component({
  imports: [JourPipe, RouterLink],
  template: `
    <h1>Paiements cash en attente</h1>
    @for (x of attente(); track x.a.id) {
      <div class="carte ligne entre">
        <div>
          <strong
            ><a [routerLink]="['/equipe/clients', x.a.clientId]">{{ x.nom }}</a></strong
          ><br />
          {{ x.a.nom }} · {{ x.a.prix }} € · valable jusqu’au {{ x.a.fin | jour }}
        </div>
        <button type="button" class="accent" (click)="valider(x.a, x.nom)">Paiement reçu</button>
      </div>
    } @empty {
      <p>Aucun paiement en attente.</p>
    }
  `,
})
export class Paiements {
  private readonly store = inject(Store);
  private readonly subscriptions = inject(Subscriptions);
  private readonly ui = injectUi();

  protected readonly attente = computed(() => {
    const db = this.store.db();
    // Une séance unique déjà consommée mais impayée reste à encaisser même après sa validité.
    return db.abonnements
      .filter((a) => !a.paye && !a.annule)
      .map((a) => ({ a, nom: nomComplet(db, a.clientId) }));
  });

  valider(a: Abonnement, nom: string): void {
    if (this.ui.confirmer(`Paiement de ${a.prix} € reçu de ${nom} ?`)) {
      this.ui.tenter(
        () => this.subscriptions.validerCash(a.id),
        'Paiement validé, client notifié.',
      );
    }
  }
}
