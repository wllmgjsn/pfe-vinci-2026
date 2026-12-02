/** Génération des séances à partir des créneaux (UC13, UC15, R10). */
import { addDays, iso, jourFerie, weekday } from './dates';
import { Db, Seance } from './models';
import { debutSeance, HORIZON_SEMAINES } from './rules';

export const estFerme = (db: Db, date: string): boolean =>
  jourFerie(date) !== null || db.conges.some((c) => date >= c.debut && date <= c.fin);

/**
 * Crée les séances manquantes et rouvre celles qui ne sont plus en congé.
 * Les séances annulées par le gestionnaire (UC16) restent annulées.
 * La désinscription des clients est faite avant, par l'appelant.
 */
export function synchroniserSeances(db: Db, now: Date): void {
  const today = iso(now);
  const parId = new Map(db.seances.map((s) => [s.id, s]));

  for (let i = 0; i < HORIZON_SEMAINES * 7; i++) {
    const date = addDays(today, i);
    for (const c of db.creneaux) {
      if (c.jour !== weekday(date)) continue;
      const id = `${c.id}_${date}`;
      if (parId.has(id) || estFerme(db, date)) continue;
      const seance: Seance = {
        id,
        creneauId: c.id,
        date,
        heure: c.heure,
        capacite: c.capacite,
        capacitePropre: false,
        statut: 'prevue',
      };
      if (debutSeance(seance) <= now) continue;
      db.seances.push(seance);
      parId.set(id, seance);
    }
  }

  for (const s of db.seances) {
    if (debutSeance(s) <= now) continue;
    if (s.statut === 'prevue' && estFerme(db, s.date)) s.statut = 'conge';
    else if (s.statut === 'conge' && !estFerme(db, s.date)) s.statut = 'prevue';
  }
}
