import { Injectable, signal } from '@angular/core';

export interface Confirmation {
  question: string;
  danger: boolean;
}

/** Toast et boîte de confirmation partagés, affichés par le composant racine. */
@Injectable({ providedIn: 'root' })
export class Ui {
  readonly message = signal<{ texte: string; erreur: boolean } | null>(null);
  readonly confirmation = signal<Confirmation | null>(null);
  private minuteur?: ReturnType<typeof setTimeout>;
  private reponse?: (ok: boolean) => void;

  afficher(texte: string, erreur = false): void {
    clearTimeout(this.minuteur);
    this.message.set({ texte, erreur });
    this.minuteur = setTimeout(() => this.message.set(null), 5000);
  }

  /** Résout true sur « Confirmer », false sur « Annuler » ou Échap. */
  confirmer(question: string, danger = false): Promise<boolean> {
    this.reponse?.(false);
    this.confirmation.set({ question, danger });
    return new Promise((resolve) => (this.reponse = resolve));
  }

  repondre(ok: boolean): void {
    const reponse = this.reponse;
    this.reponse = undefined;
    this.confirmation.set(null);
    reponse?.(ok);
  }
}
