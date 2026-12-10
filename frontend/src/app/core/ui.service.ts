import { Injectable, signal } from '@angular/core';

export interface Confirmation {
  question: string;
  danger: boolean;
}

/** Shared toast and confirmation dialog displayed by the root component. */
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

  /** Resolves to true on confirmation and false on cancellation or Escape. */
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
