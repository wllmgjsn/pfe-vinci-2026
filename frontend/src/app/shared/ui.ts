import { inject, Injectable, Pipe, PipeTransform, signal } from '@angular/core';
import { formatDate, formatDateTime } from '../core/dates';
import { ErreurMetier } from '../core/store';

@Injectable({ providedIn: 'root' })
export class Ui {
  readonly message = signal<{ texte: string; erreur: boolean } | null>(null);
  private minuteur?: ReturnType<typeof setTimeout>;

  /** Exécute une action métier et affiche le résultat. Renvoie false si elle est refusée. */
  tenter(action: () => unknown, succes?: string): boolean {
    try {
      action();
      if (succes) this.afficher(succes);
      return true;
    } catch (e) {
      if (!(e instanceof ErreurMetier)) throw e;
      this.afficher(e.message, true);
      return false;
    }
  }

  afficher(texte: string, erreur = false): void {
    clearTimeout(this.minuteur);
    this.message.set({ texte, erreur });
    this.minuteur = setTimeout(() => this.message.set(null), 6000);
  }

  confirmer(question: string): boolean {
    return window.confirm(question);
  }
}

@Pipe({ name: 'jour' })
export class JourPipe implements PipeTransform {
  transform = (date: string) => formatDate(date);
}

@Pipe({ name: 'moment' })
export class MomentPipe implements PipeTransform {
  transform = (date: string) => formatDateTime(date);
}

export const LIBELLES: Record<string, string> = {
  actif: 'Actif',
  attente: 'En attente de paiement',
  'a-venir': 'À venir',
  expire: 'Expiré',
  epuise: 'Épuisé',
  annule: 'Annulé',
  inscrit: 'Inscrit',
  present: 'Présent',
  absent: 'Absent',
  annulee: 'Annulée',
  'annulee-tard': 'Annulée hors délai',
};

@Pipe({ name: 'libelle' })
export class LibellePipe implements PipeTransform {
  transform = (code: string) => LIBELLES[code] ?? code;
}

export function injectUi(): Ui {
  return inject(Ui);
}
