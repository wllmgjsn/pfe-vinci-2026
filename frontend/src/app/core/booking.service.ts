/** Réservations côté client et inscriptions à l'accueil (UC07 à UC10, UC18, UC19, UC24, UC28). */
import { inject, Injectable } from '@angular/core';
import { Auth, STAFF } from './auth.service';
import { addDays, formatDate, iso } from './dates';
import { Db, ModePaiement, Reservation, Seance } from './models';
import {
  abonnementPour,
  dansLesDelais,
  finSeance,
  inscrits,
  PRIX_SEANCE_UNIQUE,
  placesRestantes,
  reservationOuverte,
  VALIDITE_UNIQUE_JOURS,
} from './rules';
import { ErreurMetier, notifier, notifierGestionnaires, Store, uid } from './store';

export const libelleSeance = (s: Seance): string => `${formatDate(s.date)} à ${s.heure}`;

const nomClient = (db: Db, id: string): string => {
  const u = db.users.find((u) => u.id === id);
  return u ? `${u.prenom} ${u.nom}` : 'Client';
};

function seanceOuErreur(db: Db, id: string): Seance {
  const s = db.seances.find((s) => s.id === id);
  if (!s || s.statut !== 'prevue') throw new ErreurMetier('Cette séance n’est pas disponible.');
  return s;
}

const dejaInscrit = (db: Db, seanceId: string, clientId: string) =>
  inscrits(db, seanceId).some((r) => r.clientId === clientId);

/** Motif de refus d'une réservation côté client, ou null si elle est possible. */
export function refus(db: Db, s: Seance, clientId: string, now: Date): string | null {
  if (s.statut !== 'prevue') return 'Séance indisponible';
  if (dejaInscrit(db, s.id, clientId)) return 'Déjà inscrit à cette séance';
  if (!reservationOuverte(s, now)) return 'Délai de réservation dépassé';
  if (placesRestantes(db, s) === 0) return 'Séance complète';
  return null;
}

function inscrire(
  db: Db,
  seanceId: string,
  clientId: string,
  abonnementId: string | null,
  now: Date,
): void {
  db.reservations.push({
    id: uid(),
    seanceId,
    clientId,
    abonnementId,
    statut: 'inscrit',
    creeLe: now.toISOString(),
  });
}

function reserverAvecAbonnement(db: Db, seanceId: string, clientId: string, now: Date): Seance {
  const s = seanceOuErreur(db, seanceId);
  const motif = refus(db, s, clientId, now);
  if (motif) throw new ErreurMetier(motif);
  const abo = abonnementPour(db, clientId, s);
  if (!abo) {
    throw new ErreurMetier('Aucun abonnement valide avec une séance disponible à cette date.');
  }
  inscrire(db, s.id, clientId, abo.id, now);
  return s;
}

/** Crée la séance unique (R6) et la réservation associée. */
export function creerSeanceUnique(
  db: Db,
  s: Seance,
  clientId: string,
  mode: ModePaiement,
  paye: boolean,
  now: Date,
): void {
  const id = uid();
  db.abonnements.push({
    id,
    clientId,
    kind: 'unique',
    nom: 'Séance unique',
    seances: 1,
    semaines: 0,
    prix: PRIX_SEANCE_UNIQUE,
    debut: iso(now),
    fin: addDays(s.date, VALIDITE_UNIQUE_JOURS),
    mode,
    paye,
    annule: false,
    creeLe: now.toISOString(),
    extensions: [],
  });
  inscrire(db, s.id, clientId, id, now);
}

/** Désinscrit en rendant la séance (R3). Une séance unique non payée est simplement abandonnée. */
export function liberer(db: Db, r: Reservation, motif: string, now: Date): void {
  r.statut = 'annulee';
  r.motif = motif;
  r.annuleeLe = now.toISOString();
  const abo = db.abonnements.find((a) => a.id === r.abonnementId);
  if (abo?.kind === 'unique' && !abo.paye) abo.annule = true;
}

export interface ControleAjout {
  complet: boolean;
  dejaInscrit: boolean;
  ferme: boolean;
  abonnement: string | null;
}

export type ModeAjout = 'abonnement' | 'unique' | 'sans-debit';

@Injectable({ providedIn: 'root' })
export class Booking {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);

  /** UC07. */
  reserver(seanceId: string): void {
    const moi = this.auth.exiger('client');
    this.store.transaction((db) => {
      const s = reserverAvecAbonnement(db, seanceId, moi.id, this.store.now());
      this.avertir(db, 'Nouvelle réservation', `${nomClient(db, moi.id)} — ${libelleSeance(s)}`);
    });
  }

  /** UC09 : ordre chronologique, jusqu'à épuisement des crédits. */
  planifier(seanceIds: string[]): {
    reservees: Seance[];
    refusees: { seance: Seance; motif: string }[];
  } {
    const moi = this.auth.exiger('client');
    return this.store.transaction((db) => {
      const reservees: Seance[] = [];
      const refusees: { seance: Seance; motif: string }[] = [];
      const choisies = db.seances
        .filter((s) => seanceIds.includes(s.id))
        .sort((a, b) => `${a.date}${a.heure}`.localeCompare(`${b.date}${b.heure}`));
      for (const s of choisies) {
        try {
          reservees.push(reserverAvecAbonnement(db, s.id, moi.id, this.store.now()));
        } catch (e) {
          if (!(e instanceof ErreurMetier)) throw e;
          refusees.push({ seance: s, motif: e.message });
        }
      }
      if (reservees.length) {
        this.avertir(
          db,
          'Nouvelles réservations',
          `${nomClient(db, moi.id)} — ${reservees.map(libelleSeance).join(', ')}`,
        );
      }
      return { reservees, refusees };
    });
  }

  /** UC08 : appelé après paiement en ligne réussi, ou au choix du cash. */
  reserverSeanceUnique(seanceId: string, mode: ModePaiement): void {
    const moi = this.auth.exiger('client');
    this.store.transaction((db) => {
      const now = this.store.now();
      const s = seanceOuErreur(db, seanceId);
      const motif = refus(db, s, moi.id, now);
      if (motif) throw new ErreurMetier(motif);
      creerSeanceUnique(db, s, moi.id, mode, mode === 'en-ligne', now);
      const qui = `${nomClient(db, moi.id)} — ${libelleSeance(s)}`;
      this.avertir(
        db,
        mode === 'cash' ? 'Séance unique à payer en cash' : 'Séance unique réservée',
        qui,
      );
      if (mode === 'en-ligne') {
        notifier(db, moi.id, 'Paiement confirmé', `Séance unique du ${libelleSeance(s)}.`, now);
      }
    });
  }

  /** UC10 : hors délai, la séance n'est pas rendue (R3, hypothèse). */
  annuler(reservationId: string): void {
    const moi = this.auth.exiger('client');
    this.store.transaction((db) => {
      const now = this.store.now();
      const r = db.reservations.find((r) => r.id === reservationId && r.clientId === moi.id);
      const s = r && db.seances.find((s) => s.id === r.seanceId);
      if (!r || !s || r.statut !== 'inscrit' || !reservationOuverte(s, now)) {
        throw new ErreurMetier('Cette réservation ne peut plus être annulée.');
      }
      if (dansLesDelais(s, now)) {
        liberer(db, r, 'Annulée par le client', now);
      } else {
        r.statut = 'annulee-tard';
        r.annuleeLe = now.toISOString();
        r.motif = 'Annulée par le client hors délai';
      }
      this.avertir(db, 'Annulation', `${nomClient(db, moi.id)} — ${libelleSeance(s)}`);
    });
  }

  controlerAjout(seanceId: string, clientId: string): ControleAjout {
    const db = this.store.db();
    const s = seanceOuErreur(db, seanceId);
    return {
      complet: placesRestantes(db, s) === 0,
      dejaInscrit: dejaInscrit(db, seanceId, clientId),
      ferme: finSeance(s) <= this.store.now(),
      abonnement: abonnementPour(db, clientId, s)?.nom ?? null,
    };
  }

  /** UC18. Seul le gestionnaire passe outre capacité, délai ou débit (R12). */
  ajouterClient(seanceId: string, clientId: string, mode: ModeAjout): void {
    this.auth.exiger(...STAFF);
    const gestionnaire = this.auth.a('gestionnaire');
    this.store.transaction((db) => {
      const now = this.store.now();
      const s = seanceOuErreur(db, seanceId);
      if (dejaInscrit(db, s.id, clientId)) throw new ErreurMetier('Déjà inscrit à cette séance.');
      if (!gestionnaire) {
        if (placesRestantes(db, s) === 0) throw new ErreurMetier('Séance complète.');
        // L'accueil peut inscrire un client arrivé pendant le cours (UC24).
        if (finSeance(s) <= now) throw new ErreurMetier('La séance est terminée.');
        if (mode === 'sans-debit') throw new ErreurMetier('Réservé au gestionnaire.');
      }
      if (mode === 'abonnement') {
        const abo = abonnementPour(db, clientId, s);
        if (!abo) throw new ErreurMetier('Ce client n’a pas d’abonnement valide.');
        inscrire(db, s.id, clientId, abo.id, now);
      } else if (mode === 'unique') {
        creerSeanceUnique(db, s, clientId, 'cash', false, now);
      } else {
        inscrire(db, s.id, clientId, null, now);
      }
      notifier(
        db,
        clientId,
        'Inscription à une séance',
        `Vous êtes inscrit le ${libelleSeance(s)}.`,
        now,
      );
    });
  }

  /** UC19. */
  retirer(reservationId: string): void {
    this.auth.exiger('gestionnaire');
    this.store.transaction((db) => {
      const now = this.store.now();
      const r = db.reservations.find((r) => r.id === reservationId && r.statut === 'inscrit');
      const s = r && db.seances.find((s) => s.id === r.seanceId);
      if (!r || !s) throw new ErreurMetier('Inscription introuvable.');
      liberer(db, r, 'Retiré par le gestionnaire', now);
      notifier(
        db,
        r.clientId,
        'Retrait d’une séance',
        `Vous avez été retiré de la séance du ${libelleSeance(s)}. La séance vous est rendue.`,
        now,
      );
    });
  }

  /** UC24 : une absence reste distincte d'une annulation. */
  enregistrerPresences(seanceId: string, presents: string[]): void {
    this.auth.exiger(...STAFF);
    this.store.transaction((db) => {
      const s = seanceOuErreur(db, seanceId);
      if (s.date > iso(this.store.now())) {
        throw new ErreurMetier('Les présences se prennent le jour de la séance.');
      }
      for (const r of inscrits(db, seanceId)) {
        r.statut = presents.includes(r.id) ? 'present' : 'absent';
      }
    });
  }

  private avertir(db: Db, titre: string, message: string): void {
    notifierGestionnaires(db, titre, message, this.store.now());
  }
}
