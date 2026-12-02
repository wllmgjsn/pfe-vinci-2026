import { Component, computed, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Auth } from '../core/auth.service';
import { Booking, libelleSeance, refus } from '../core/booking.service';
import { addDays, iso, jourFerie, monday } from '../core/dates';
import { ModePaiement, Seance } from '../core/models';
import {
  abonnementPour,
  dansLesDelais,
  debutSeance,
  DUREE_MINUTES,
  HORIZON_SEMAINES,
  limiteAnnulation,
  occupePlace,
  placesRestantes,
  PRIX_SEANCE_UNIQUE,
  reservationOuverte,
  seancesRestantes,
  statutAbonnement,
} from '../core/rules';
import { Store } from '../core/store';
import { periodePrevue, Subscriptions } from '../core/subscription.service';
import { injectUi, JourPipe, LibellePipe, MomentPipe } from '../shared/ui';

const parDate = (a: Seance, b: Seance) =>
  `${a.date}${a.heure}`.localeCompare(`${b.date}${b.heure}`);

/** UC03, UC07, UC08, UC09. */
@Component({
  imports: [JourPipe, RouterLink],
  template: `
    <h1>Horaire Aquabike</h1>
    <p class="discret">
      Séances de {{ duree }} minutes. Cochez plusieurs séances pour les planifier d’un coup.
    </p>

    <div class="ligne entre">
      <button type="button" class="secondaire" [disabled]="semaine() === 0" (click)="changer(-1)">
        ← Précédente
      </button>
      <strong>Semaine du {{ debut() | jour }}</strong>
      <button
        type="button"
        class="secondaire"
        [disabled]="semaine() >= derniere"
        (click)="changer(1)"
      >
        Suivante →
      </button>
    </div>

    @for (j of jours(); track j.date) {
      <h2>{{ j.date | jour }}</h2>
      @if (j.ferme) {
        <p class="discret">Fermé : {{ j.ferme }}</p>
      }
      @for (l of j.lignes; track l.seance.id) {
        <div class="carte ligne entre">
          <label class="case">
            <input
              type="checkbox"
              [checked]="choisies().includes(l.seance.id)"
              [disabled]="!!l.refus"
              (change)="cocher(l.seance.id)"
            />
            <span class="prix">{{ l.seance.heure }}</span>
          </label>
          @if (l.seance.statut === 'annulee') {
            <span class="badge non">Annulée</span>
          } @else {
            <span class="badge" [class.non]="l.places === 0" [class.ok]="l.places > 0">
              {{ l.places === 0 ? 'Complète' : l.places + ' / ' + l.seance.capacite + ' places' }}
            </span>
            @if (l.refus) {
              <span class="discret">{{ l.refus }}</span>
            } @else {
              <span class="ligne">
                <button type="button" [disabled]="!l.abonnement" (click)="reserver(l.seance)">
                  Réserver avec mon abonnement
                </button>
                <a
                  class="bouton secondaire"
                  routerLink="/paiement"
                  [queryParams]="{ seance: l.seance.id }"
                >
                  Séance unique {{ prixUnique }} €
                </a>
              </span>
            }
          }
        </div>
      }
    } @empty {
      <p>Aucune séance cette semaine.</p>
    }

    @if (choisies().length) {
      <div class="carte ligne entre">
        <strong>{{ choisies().length }} séance(s) sélectionnée(s)</strong>
        <span class="ligne">
          <button type="button" class="secondaire" (click)="repeter()">
            Répéter chaque semaine pendant ma validité
          </button>
          <button type="button" class="accent" (click)="planifier()">Planifier</button>
          <button type="button" class="lien" (click)="choisies.set([])">Effacer</button>
        </span>
      </div>
    }

    @if (bilan(); as b) {
      <div class="carte" role="status">
        <h3>Résultat de la planification</h3>
        @for (ligne of b; track ligne) {
          <div>{{ ligne }}</div>
        }
      </div>
    }
  `,
})
export class Horaire {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);
  private readonly booking = inject(Booking);
  private readonly ui = injectUi();

  protected readonly duree = DUREE_MINUTES;
  protected readonly prixUnique = PRIX_SEANCE_UNIQUE;
  protected readonly derniere = HORIZON_SEMAINES - 1;
  protected readonly semaine = signal(0);
  protected readonly choisies = signal<string[]>([]);
  protected readonly bilan = signal<string[] | null>(null);

  protected readonly debut = computed(() =>
    addDays(monday(iso(this.store.now())), this.semaine() * 7),
  );

  protected readonly jours = computed(() => {
    const db = this.store.db();
    const now = this.store.now();
    const moi = this.auth.user()?.id ?? '';
    return Array.from({ length: 7 }, (_, i) => addDays(this.debut(), i))
      .filter((date) => date >= iso(now))
      .map((date) => {
        const ferme =
          jourFerie(date) ?? db.conges.find((c) => date >= c.debut && date <= c.fin)?.libelle;
        // R13 : aucune information sur le coach n'est affichée.
        const lignes = ferme
          ? []
          : db.seances
              .filter((s) => s.date === date && (s.statut === 'prevue' || s.statut === 'annulee'))
              .filter((s) => debutSeance(s) > now)
              .sort(parDate)
              .map((seance) => ({
                seance,
                places: placesRestantes(db, seance),
                refus: refus(db, seance, moi, now),
                abonnement: abonnementPour(db, moi, seance),
              }));
        return { date, ferme, lignes };
      })
      .filter((j) => j.ferme || j.lignes.length);
  });

  changer(delta: number): void {
    this.semaine.update((s) => s + delta);
  }

  cocher(id: string): void {
    this.choisies.update((c) => (c.includes(id) ? c.filter((x) => x !== id) : [...c, id]));
  }

  reserver(seance: Seance): void {
    this.ui.tenter(() => this.booking.reserver(seance.id), `Réservé : ${libelleSeance(seance)}.`);
  }

  /** Ex. : tous les lundis à 18h30 tant qu'un abonnement couvre la date. */
  repeter(): void {
    const db = this.store.db();
    const moi = this.auth.user()!.id;
    const modeles = db.seances.filter((s) => this.choisies().includes(s.id));
    const suite = db.seances.filter(
      (s) =>
        !refus(db, s, moi, this.store.now()) &&
        abonnementPour(db, moi, s) &&
        modeles.some((m) => m.creneauId === s.creneauId && s.date >= m.date),
    );
    this.choisies.set([...new Set([...this.choisies(), ...suite.map((s) => s.id)])]);
  }

  planifier(): void {
    this.ui.tenter(() => {
      const { reservees, refusees } = this.booking.planifier(this.choisies());
      this.bilan.set([
        ...reservees.map((s) => `✓ ${libelleSeance(s)}`),
        ...refusees.map((r) => `✗ ${libelleSeance(r.seance)} : ${r.motif}`),
      ]);
      this.choisies.set([]);
    });
  }
}

/** UC26, point de départ de UC04. */
@Component({
  imports: [RouterLink],
  template: `
    <h1>Formules Aquabike</h1>
    <div class="grille">
      @for (f of store.db().formules; track f.id) {
        <div class="carte">
          <h3>{{ f.nom }}</h3>
          <p class="prix">{{ f.prix }} €</p>
          <p>Valable {{ f.semaines }} semaines. Les séances non utilisées sont perdues.</p>
          @if (auth.a('client')) {
            <a class="bouton accent" routerLink="/paiement" [queryParams]="{ formule: f.id }"
              >Acheter</a
            >
          }
        </div>
      }
      <div class="carte">
        <h3>Séance unique</h3>
        <p class="prix">{{ prixUnique }} €</p>
        <p>Une seule réservation, à choisir dans l’horaire.</p>
        @if (auth.a('client')) {
          <a class="bouton secondaire" routerLink="/horaire">Voir l’horaire</a>
        }
      </div>
    </div>
  `,
})
export class Formules {
  protected readonly store = inject(Store);
  protected readonly auth = inject(Auth);
  protected readonly prixUnique = PRIX_SEANCE_UNIQUE;
}

/** UC04 à UC06 et UC08. Le module de paiement est simulé : aucune donnée bancaire. */
@Component({
  imports: [JourPipe, RouterLink],
  template: `
    <div class="etroit">
      @if (article(); as a) {
        @if (!module()) {
          <h1>Paiement</h1>
          <div class="carte">
            <h3>{{ a.titre }}</h3>
            <p class="prix">{{ a.prix }} €</p>
            @if (a.periode; as p) {
              <p>
                Valable du <strong>{{ p.debut | jour }}</strong> au
                <strong>{{ p.fin | jour }}</strong>.
              </p>
              @if (p.precedentId) {
                <p class="discret">
                  Vous avez déjà un abonnement : celui-ci est mis en file et démarre dès que le
                  précédent est épuisé ou expiré.
                </p>
              }
            }
            <div class="formulaire">
              <button type="button" class="accent" (click)="module.set(true)">
                Payer en ligne
              </button>
              <button type="button" class="secondaire" (click)="payer('cash')">
                Payer sur place (cash)
              </button>
            </div>
          </div>
        } @else {
          <h1>Module de paiement (simulation)</h1>
          <div class="carte formulaire">
            <p>
              Montant à payer en une fois : <strong>{{ a.prix }} €</strong>
            </p>
            <button type="button" class="accent" (click)="payer('en-ligne')">
              Simuler un paiement accepté
            </button>
            <button type="button" class="danger" (click)="refuser()">
              Simuler un paiement refusé
            </button>
            <button type="button" class="lien" (click)="module.set(false)">Abandonner</button>
          </div>
        }
      } @else {
        <p>Rien à payer. <a routerLink="/formules">Voir les formules</a></p>
      }
    </div>
  `,
})
export class Paiement {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);
  private readonly subscriptions = inject(Subscriptions);
  private readonly booking = inject(Booking);
  private readonly router = inject(Router);
  private readonly ui = injectUi();

  readonly formule = input<string>();
  readonly seance = input<string>();
  protected readonly module = signal(false);

  protected readonly article = computed(() => {
    const db = this.store.db();
    const moi = this.auth.user()?.id ?? '';
    const f = db.formules.find((f) => f.id === this.formule());
    if (f) {
      const periode = periodePrevue(db, moi, f.semaines, this.store.now());
      return { titre: `Abonnement ${f.nom}`, prix: f.prix, periode };
    }
    const s = db.seances.find((s) => s.id === this.seance());
    return s
      ? { titre: `Séance unique du ${libelleSeance(s)}`, prix: PRIX_SEANCE_UNIQUE, periode: null }
      : null;
  });

  payer(mode: ModePaiement): void {
    const formule = this.formule();
    const cash = mode === 'cash';
    const ok = this.ui.tenter(
      () =>
        formule
          ? this.subscriptions.acheter(formule, mode)
          : this.booking.reserverSeanceUnique(this.seance()!, mode),
      cash ? 'Enregistré. Payez à l’accueil pour valider.' : 'Paiement confirmé.',
    );
    if (ok) void this.router.navigateByUrl('/reservations');
    else this.module.set(false);
  }

  refuser(): void {
    this.module.set(false);
    this.ui.afficher('Paiement refusé : rien n’a été enregistré, vous pouvez réessayer.', true);
  }
}

/** UC10, UC11, UC27. */
@Component({
  imports: [JourPipe, LibellePipe, MomentPipe, RouterLink],
  template: `
    <h1>Mes séances</h1>

    <h2>Mes abonnements</h2>
    <div class="grille">
      @for (x of abonnements(); track x.a.id) {
        <div class="carte">
          <h3>{{ x.a.nom }}</h3>
          <span
            class="badge"
            [class.ok]="x.statut === 'actif'"
            [class.attention]="x.statut === 'attente'"
          >
            {{ x.statut | libelle }}
          </span>
          <p class="prix">{{ x.restantes }} / {{ x.a.seances }}</p>
          <p class="discret">
            séance(s) restante(s)<br />
            @if (x.statut === 'a-venir') {
              à partir du {{ x.a.debut | jour }}<br />
            }
            valable jusqu’au {{ x.a.fin | jour }}
          </p>
        </div>
      } @empty {
        <p>Aucun abonnement en cours. <a routerLink="/formules">Voir les formules</a></p>
      }
    </div>

    <h2>Prochaines séances</h2>
    @for (l of avenir(); track l.r.id) {
      <div class="carte ligne entre">
        <div>
          <strong>{{ l.s.date | jour }} à {{ l.s.heure }}</strong
          ><br />
          <span class="discret">Annulation sans perte avant le {{ l.limite | moment }}</span>
        </div>
        <button type="button" class="danger" (click)="annuler(l.r.id, l.s)">Annuler</button>
      </div>
    } @empty {
      <p>Aucune réservation. <a routerLink="/horaire">Voir l’horaire</a></p>
    }

    <h2>Historique</h2>
    <div class="defilement">
      <table>
        <thead>
          <tr>
            <th>Date</th>
            <th>Heure</th>
            <th>Statut</th>
            <th>Motif</th>
          </tr>
        </thead>
        <tbody>
          @for (l of historique(); track l.r.id) {
            <tr>
              <td>{{ l.s.date | jour }}</td>
              <td>{{ l.s.heure }}</td>
              <td>{{ l.r.statut | libelle }}</td>
              <td class="discret">{{ l.r.motif }}</td>
            </tr>
          } @empty {
            <tr>
              <td colspan="4">Rien pour le moment.</td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class MesReservations {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);
  private readonly booking = inject(Booking);
  private readonly ui = injectUi();

  protected readonly abonnements = computed(() => {
    const db = this.store.db();
    return db.abonnements
      .filter((a) => a.clientId === this.auth.user()?.id)
      .map((a) => ({
        a,
        statut: statutAbonnement(db, a, this.store.now()),
        restantes: seancesRestantes(db, a),
      }))
      .filter((x) => ['actif', 'attente', 'a-venir'].includes(x.statut))
      .sort((x, y) => x.a.debut.localeCompare(y.a.debut));
  });

  private readonly lignes = computed(() => {
    const db = this.store.db();
    const seances = new Map(db.seances.map((s) => [s.id, s]));
    return db.reservations
      .filter((r) => r.clientId === this.auth.user()?.id && seances.has(r.seanceId))
      .map((r) => {
        const s = seances.get(r.seanceId)!;
        const futur =
          occupePlace(r) && r.statut === 'inscrit' && reservationOuverte(s, this.store.now());
        return { r, s, futur, limite: limiteAnnulation(s).toISOString() };
      })
      .sort((a, b) => parDate(a.s, b.s));
  });

  protected readonly avenir = computed(() => this.lignes().filter((l) => l.futur));
  protected readonly historique = computed(() =>
    this.lignes()
      .filter((l) => !l.futur)
      .reverse(),
  );

  annuler(id: string, s: Seance): void {
    const question = dansLesDelais(s, this.store.now())
      ? `Annuler la séance du ${libelleSeance(s)} ? Elle sera rendue à votre abonnement.`
      : `Le délai d’annulation est dépassé : la séance du ${libelleSeance(s)} ne sera PAS rendue. Annuler quand même ?`;
    if (this.ui.confirmer(question)) {
      this.ui.tenter(() => this.booking.annuler(id), 'Réservation annulée.');
    }
  }
}
