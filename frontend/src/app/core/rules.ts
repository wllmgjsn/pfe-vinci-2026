/** Règles métier pures (R1 à R10). Aucune dépendance à Angular. */
import { addDays, iso, toDate } from './dates';
import { Abonnement, Db, Reservation, Seance } from './models';

export const DUREE_MINUTES = 45; // R1
export const CAPACITE_DEFAUT = 16; // R1
export const PRIX_SEANCE_UNIQUE = 17; // R6
export const VALIDITE_UNIQUE_JOURS = 30; // hypothèse : crédit rendu après une annulation
export const LIMITE_RESERVATION_MINUTES = 0; // R7 : à confirmer (0 ou 30)
export const SEUIL_ANNULATION_SEANCE = 6;
export const HORIZON_SEMAINES = 16;

export const debutSeance = (s: Seance): Date => toDate(s.date, s.heure);
export const finSeance = (s: Seance): Date =>
  new Date(debutSeance(s).getTime() + DUREE_MINUTES * 60_000);

/** R7 : réservation possible jusqu'au début de la séance (moins la limite). */
export function reservationOuverte(s: Seance, now: Date): boolean {
  return now.getTime() < debutSeance(s).getTime() - LIMITE_RESERVATION_MINUTES * 60_000;
}

/**
 * R8 : cours du matin (avant 12h) → la veille avant 20h ;
 * sinon → le jour même avant 12h (les cours d'après-midi suivent la règle du soir).
 */
export function limiteAnnulation(s: Seance): Date {
  return Number(s.heure.slice(0, 2)) < 12
    ? toDate(addDays(s.date, -1), '20:00')
    : toDate(s.date, '12:00');
}

export const dansLesDelais = (s: Seance, now: Date): boolean => now < limiteAnnulation(s);

/** La réservation occupe un vélo. */
export const occupePlace = (r: Reservation): boolean =>
  r.statut === 'inscrit' || r.statut === 'present' || r.statut === 'absent';

/** R3 : la réservation consomme un crédit (une annulation hors délai ne le rend pas). */
export const consomme = (r: Reservation): boolean => occupePlace(r) || r.statut === 'annulee-tard';

export const inscrits = (db: Db, seanceId: string): Reservation[] =>
  db.reservations.filter((r) => r.seanceId === seanceId && occupePlace(r));

export const placesRestantes = (db: Db, s: Seance): number =>
  Math.max(0, s.capacite - inscrits(db, s.id).length);

export const seancesRestantes = (db: Db, a: Abonnement): number =>
  Math.max(
    0,
    a.seances - db.reservations.filter((r) => r.abonnementId === a.id && consomme(r)).length,
  );

export type StatutAbonnement = 'actif' | 'attente' | 'a-venir' | 'expire' | 'epuise' | 'annule';

export function statutAbonnement(db: Db, a: Abonnement, now: Date): StatutAbonnement {
  const today = iso(now);
  if (a.annule) return 'annule';
  if (a.fin < today) return 'expire'; // R4
  if (!a.paye) return 'attente'; // R9
  if (seancesRestantes(db, a) === 0) return 'epuise';
  return a.debut > today ? 'a-venir' : 'actif';
}

/** R2, R3, R9 : peut-on payer cette séance avec cet abonnement ? */
export function couvre(db: Db, a: Abonnement, s: Seance): boolean {
  return !a.annule && a.paye && s.date >= a.debut && s.date <= a.fin && seancesRestantes(db, a) > 0;
}

/** Abonnement à débiter : celui qui expire le plus tôt. */
export function abonnementPour(db: Db, clientId: string, s: Seance): Abonnement | undefined {
  return db.abonnements
    .filter((a) => a.clientId === clientId && couvre(db, a, s))
    .sort((a, b) => a.fin.localeCompare(b.fin) || a.creeLe.localeCompare(b.creeLe))[0];
}

export const finValidite = (debut: string, semaines: number): string =>
  addDays(debut, semaines * 7 - 1);

/** R5 : un abonnement en file démarre dès que le précédent est épuisé ou expiré. */
export function activerFile(db: Db, now: Date): void {
  const today = iso(now);
  for (const a of db.abonnements) {
    if (!a.precedentId || !a.paye || a.annule || a.debut <= today) continue;
    const prec = db.abonnements.find((p) => p.id === a.precedentId);
    const libre =
      !prec || prec.annule || prec.fin < today || (prec.paye && seancesRestantes(db, prec) === 0);
    if (!libre) continue;
    // Les séances déjà réservées avec cet abonnement doivent rester dans la validité.
    const derniere = db.reservations
      .filter((r) => r.abonnementId === a.id && occupePlace(r))
      .map((r) => db.seances.find((s) => s.id === r.seanceId)?.date ?? '')
      .sort()
      .at(-1);
    const fin = finValidite(today, a.semaines);
    a.debut = today;
    a.fin = derniere && derniere > fin ? derniere : fin;
  }
}
