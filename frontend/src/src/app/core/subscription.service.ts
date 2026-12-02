/** Abonnements et paiements (UC04 à UC06, UC20, UC21). */
import { inject, Injectable } from '@angular/core';
import { Auth, STAFF } from './auth.service';
import { addDays, formatDate, iso } from './dates';
import { Abonnement, Db, Formule, ModePaiement } from './models';
import { finValidite, statutAbonnement } from './rules';
import { ErreurMetier, notifier, notifierGestionnaires, Store, uid } from './store';

/** UC04 / R5 : dates prévues, et abonnement derrière lequel se mettre en file. */
export function periodePrevue(
  db: Db,
  clientId: string,
  semaines: number,
  now: Date,
): { debut: string; fin: string; precedentId?: string } {
  const precedent = db.abonnements
    .filter((a) => a.clientId === clientId && a.kind === 'formule')
    .filter((a) => ['actif', 'attente', 'a-venir'].includes(statutAbonnement(db, a, now)))
    .sort((a, b) => a.fin.localeCompare(b.fin))
    .at(-1);
  const debut = precedent ? addDays(precedent.fin, 1) : iso(now);
  return { debut, fin: finValidite(debut, semaines), precedentId: precedent?.id };
}

function creer(
  db: Db,
  clientId: string,
  f: Formule,
  mode: ModePaiement,
  paye: boolean,
  now: Date,
): void {
  db.abonnements.push({
    id: uid(),
    clientId,
    kind: 'formule',
    nom: f.nom,
    seances: f.seances,
    semaines: f.semaines,
    prix: f.prix,
    ...periodePrevue(db, clientId, f.semaines, now),
    mode,
    paye,
    annule: false,
    creeLe: now.toISOString(),
    extensions: [],
  });
}

function formuleOuErreur(db: Db, id: string): Formule {
  const f = db.formules.find((f) => f.id === id);
  if (!f) throw new ErreurMetier('Formule introuvable.');
  return f;
}

/** Les abonnements en file derrière `a` suivent sa nouvelle date de fin. */
function decalerFile(db: Db, a: Abonnement, now: Date): void {
  for (const suivant of db.abonnements.filter((x) => x.precedentId === a.id && !x.annule)) {
    if (suivant.debut <= iso(now) || suivant.debut > a.fin) continue;
    suivant.debut = addDays(a.fin, 1);
    suivant.fin = finValidite(suivant.debut, suivant.semaines);
    decalerFile(db, suivant, now);
  }
}

@Injectable({ providedIn: 'root' })
export class Subscriptions {
  private readonly store = inject(Store);
  private readonly auth = inject(Auth);

  /** UC04 : en ligne, appelé seulement après un paiement réussi (UC05) ; cash en attente (UC06). */
  acheter(formuleId: string, mode: ModePaiement): void {
    const moi = this.auth.exiger('client');
    this.store.transaction((db) => {
      const now = this.store.now();
      const f = formuleOuErreur(db, formuleId);
      creer(db, moi.id, f, mode, mode === 'en-ligne', now);
      if (mode === 'en-ligne') {
        notifier(db, moi.id, 'Paiement confirmé', `Votre abonnement ${f.nom} est enregistré.`, now);
      } else {
        notifierGestionnaires(
          db,
          'Paiement cash à valider',
          `${moi.prenom} ${moi.nom} — ${f.nom}`,
          now,
        );
      }
    });
  }

  /** UC21, alternative : vente au comptoir, validée immédiatement. */
  vendreAuComptoir(clientId: string, formuleId: string): void {
    this.auth.exiger(...STAFF);
    this.store.transaction((db) => {
      const now = this.store.now();
      const f = formuleOuErreur(db, formuleId);
      creer(db, clientId, f, 'cash', true, now);
      notifier(db, clientId, 'Abonnement activé', `Votre abonnement ${f.nom} est payé.`, now);
    });
  }

  /** UC21. */
  validerCash(abonnementId: string): void {
    this.auth.exiger(...STAFF);
    this.store.transaction((db) => {
      const now = this.store.now();
      const a = db.abonnements.find((a) => a.id === abonnementId);
      if (!a || a.paye || a.annule) throw new ErreurMetier('Aucun paiement en attente.');
      a.paye = true;
      // Sans file d'attente, la validité commence au moment du paiement.
      if (a.kind === 'formule' && !a.precedentId) {
        a.debut = iso(now);
        a.fin = finValidite(a.debut, a.semaines);
      }
      notifier(db, a.clientId, 'Paiement validé', `Votre paiement (${a.nom}) a été reçu.`, now);
    });
  }

  /** UC20. */
  etendre(abonnementId: string, nouvelleFin: string, motif: string): void {
    this.auth.exiger('gestionnaire');
    this.store.transaction((db) => {
      const now = this.store.now();
      const a = db.abonnements.find((a) => a.id === abonnementId && !a.annule);
      if (!a) throw new ErreurMetier('Abonnement introuvable.');
      if (!nouvelleFin || nouvelleFin <= a.fin) {
        throw new ErreurMetier('La nouvelle date doit être postérieure à la fin actuelle.');
      }
      if (!motif.trim()) throw new ErreurMetier('Indiquez un motif.');
      a.extensions.push({ date: now.toISOString(), ancienneFin: a.fin, nouvelleFin, motif });
      a.fin = nouvelleFin;
      decalerFile(db, a, now);
      notifier(
        db,
        a.clientId,
        'Abonnement prolongé',
        `Votre abonnement est valable jusqu’au ${formatDate(nouvelleFin)} (${motif}).`,
        now,
      );
    });
  }
}
