/** Horaire, capacité, congés et annulations (UC13 à UC16, UC29, UC30). */
import { inject, Injectable } from '@angular/core';
import { Auth } from './auth.service';
import { libelleSeance, liberer } from './booking.service';
import { iso } from './dates';
import { Db, Seance } from './models';
import { debutSeance, inscrits } from './rules';
import { ErreurMetier, notifier, Store, uid } from './store';

/** Désinscrit tout le monde, rend les séances et notifie (R11). */
function desinscrireTous(db: Db, s: Seance, titre: string, message: string, now: Date): number {
  const liste = inscrits(db, s.id);
  for (const r of liste) {
    liberer(db, r, titre, now);
    notifier(db, r.clientId, titre, message, now);
  }
  return liste.length;
}

const aVenir = (db: Db, now: Date) => db.seances.filter((s) => debutSeance(s) > now);

function exigerCapacite(capacite: number): void {
  if (!Number.isInteger(capacite) || capacite < 1) {
    throw new ErreurMetier('La capacité doit être un nombre entier positif.');
  }
}

function verifierCapacite(db: Db, seances: Seance[], capacite: number): void {
  const pleine = seances.find((s) => inscrits(db, s.id).length > capacite);
  if (pleine) {
    throw new ErreurMetier(
      `Capacité refusée : ${inscrits(db, pleine.id).length} inscrits le ${libelleSeance(pleine)}. Retirez d’abord des clients.`,
    );
  }
}

function exigerPeriode(db: Db, debut: string, fin: string, today: string, ignorer?: string): void {
  if (!debut || !fin || fin < debut) throw new ErreurMetier('Période invalide.');
  if (fin < today) throw new ErreurMetier('La période est déjà passée.');
  if (db.conges.some((c) => c.id !== ignorer && debut <= c.fin && fin >= c.debut)) {
    throw new ErreurMetier('Cette période chevauche un congé existant.');
  }
}

function fermer(db: Db, debut: string, fin: string, now: Date): number {
  return aVenir(db, now)
    .filter((s) => s.statut === 'prevue' && s.date >= debut && s.date <= fin)
    .reduce(
      (n, s) =>
        n +
        desinscrireTous(
          db,
          s,
          'Congé : reprenez rendez-vous',
          `La séance du ${libelleSeance(s)} tombe pendant un congé. Elle vous est rendue : réservez une autre date.`,
          now,
        ),
      0,
    );
}

@Injectable({ providedIn: 'root' })
export class Schedule {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);

  /** UC13 : création ou modification d'un créneau récurrent. */
  enregistrerCreneau(id: string | null, jour: number, heure: string, capacite: number): void {
    this.auth.exiger('gestionnaire');
    exigerCapacite(capacite);
    if (jour < 1 || jour > 7 || !heure) throw new ErreurMetier('Jour et heure sont obligatoires.');
    this.store.transaction((db) => {
      const now = this.store.now();
      if (db.creneaux.some((c) => c.id !== id && c.jour === jour && c.heure === heure)) {
        throw new ErreurMetier('Un créneau existe déjà à ce moment.');
      }
      if (!id) {
        db.creneaux.push({ id: uid(), jour, heure, capacite });
        return;
      }
      const c = db.creneaux.find((c) => c.id === id);
      if (!c) throw new ErreurMetier('Créneau introuvable.');
      const futures = aVenir(db, now).filter((s) => s.creneauId === id);
      if (c.jour !== jour || c.heure !== heure) {
        this.retirerFutures(db, futures, 'modifiée', now);
        // Nouvel identifiant : les anciennes séances restent dans l'historique.
        Object.assign(c, { id: uid(), jour, heure, capacite });
      } else {
        const suivent = futures.filter((s) => !s.capacitePropre);
        verifierCapacite(db, suivent, capacite);
        c.capacite = capacite;
        suivent.forEach((s) => (s.capacite = capacite));
      }
    });
  }

  supprimerCreneau(id: string): void {
    this.auth.exiger('gestionnaire');
    this.store.transaction((db) => {
      const now = this.store.now();
      this.retirerFutures(
        db,
        aVenir(db, now).filter((s) => s.creneauId === id),
        'supprimée',
        now,
      );
      db.creneaux = db.creneaux.filter((c) => c.id !== id);
    });
  }

  /** UC14, sur une séance précise. */
  fixerCapacite(seanceId: string, capacite: number): void {
    this.auth.exiger('gestionnaire');
    exigerCapacite(capacite);
    this.store.transaction((db) => {
      const s = db.seances.find((s) => s.id === seanceId);
      if (!s) throw new ErreurMetier('Séance introuvable.');
      verifierCapacite(db, [s], capacite);
      s.capacite = capacite;
      s.capacitePropre = true;
    });
  }

  /** UC16. */
  annulerSeance(seanceId: string, motif: string): void {
    this.auth.exiger('gestionnaire');
    if (!motif.trim()) throw new ErreurMetier('Indiquez un motif.');
    this.store.transaction((db) => {
      const now = this.store.now();
      const s = aVenir(db, now).find((s) => s.id === seanceId && s.statut === 'prevue');
      if (!s) throw new ErreurMetier('Cette séance ne peut plus être annulée.');
      s.statut = 'annulee';
      s.motifAnnulation = motif;
      desinscrireTous(
        db,
        s,
        'Séance annulée',
        `La séance du ${libelleSeance(s)} est annulée (${motif}). Elle vous est rendue.`,
        now,
      );
    });
  }

  /** UC15. Renvoie le nombre d'inscriptions annulées. */
  ajouterConge(debut: string, fin: string, libelle: string): number {
    this.auth.exiger('gestionnaire');
    return this.store.transaction((db) => {
      const now = this.store.now();
      exigerPeriode(db, debut, fin, iso(now));
      db.conges.push({ id: uid(), debut, fin, libelle: libelle.trim() || 'Congé' });
      return fermer(db, debut, fin, now);
    });
  }

  /** UC29. */
  modifierConge(id: string, debut: string, fin: string, libelle: string): number {
    this.auth.exiger('gestionnaire');
    return this.store.transaction((db) => {
      const now = this.store.now();
      const c = db.conges.find((c) => c.id === id);
      if (!c) throw new ErreurMetier('Congé introuvable.');
      exigerPeriode(db, debut, fin, iso(now), id);
      Object.assign(c, { debut, fin, libelle: libelle.trim() || 'Congé' });
      return fermer(db, debut, fin, now);
    });
  }

  /** UC30 : les séances à venir sont rouvertes par la synchronisation. */
  supprimerConge(id: string): void {
    this.auth.exiger('gestionnaire');
    this.store.transaction((db) => {
      db.conges = db.conges.filter((c) => c.id !== id);
    });
  }

  private retirerFutures(db: Db, seances: Seance[], quoi: string, now: Date): void {
    for (const s of seances) {
      desinscrireTous(
        db,
        s,
        `Séance ${quoi}`,
        `La séance du ${libelleSeance(s)} est ${quoi}. Elle vous est rendue.`,
        now,
      );
      s.statut = 'supprimee';
    }
  }
}
