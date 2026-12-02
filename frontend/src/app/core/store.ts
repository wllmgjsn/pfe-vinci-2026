/**
 * Simulation du backend : état en signal, persisté dans localStorage.
 * Chaque écriture passe par `transaction` : tout réussit, ou rien n'est modifié.
 */
import { DestroyRef, inject, Injectable, InjectionToken, signal } from '@angular/core';
import { Db, Mail, Notif } from './models';
import { synchroniserSeances } from './planning';
import { activerFile } from './rules';
import { seed } from './seed';

export const CLOCK = new InjectionToken<() => Date>('CLOCK', {
  providedIn: 'root',
  factory: () => () => new Date(),
});

const CLE = 'kineline.db.v1';

export class ErreurMetier extends Error {}

export const uid = (): string => Math.random().toString(36).slice(2, 10);

@Injectable({ providedIn: 'root' })
export class Store {
  private readonly clock = inject(CLOCK);
  private readonly etat = signal<Db>(this.charger());
  readonly db = this.etat.asReadonly();

  constructor() {
    const surStockage = (e: StorageEvent) => {
      if (e.key === CLE) this.etat.set(this.charger());
    };
    window.addEventListener('storage', surStockage);
    inject(DestroyRef).onDestroy(() => window.removeEventListener('storage', surStockage));
    this.transaction(() => undefined);
  }

  now(): Date {
    return this.clock();
  }

  transaction<T>(action: (db: Db) => T): T {
    // Relit le stockage pour tenir compte des autres onglets avant d'écrire (UC28).
    const db = this.lire() ?? structuredClone(this.etat());
    const now = this.now();
    synchroniserSeances(db, now);
    activerFile(db, now);
    const resultat = action(db);
    synchroniserSeances(db, now);
    activerFile(db, now);
    localStorage.setItem(CLE, JSON.stringify(db));
    this.etat.set(db);
    return resultat;
  }

  reinitialiser(): void {
    localStorage.removeItem(CLE);
    this.etat.set(this.charger());
  }

  private lire(): Db | null {
    try {
      const brut = localStorage.getItem(CLE);
      return brut ? (JSON.parse(brut) as Db) : null;
    } catch {
      return null;
    }
  }

  private charger(): Db {
    const existant = this.lire();
    if (existant) return existant;
    const db = seed(this.clock());
    localStorage.setItem(CLE, JSON.stringify(db));
    return db;
  }
}

/** Notification dans l'application + mail simulé (UC12, UC22). */
export function notifier(db: Db, userId: string, titre: string, message: string, now: Date): void {
  const notif: Notif = { id: uid(), userId, titre, message, date: now.toISOString(), lue: false };
  db.notifs.push(notif);
  const user = db.users.find((u) => u.id === userId);
  if (user) envoyerMail(db, user.mail, titre, message, now);
}

export function notifierGestionnaires(db: Db, titre: string, message: string, now: Date): void {
  for (const u of db.users.filter((u) => u.role === 'gestionnaire' && u.actif)) {
    notifier(db, u.id, titre, message, now);
  }
}

export function envoyerMail(
  db: Db,
  a: string,
  sujet: string,
  corps: string,
  now: Date,
  lien?: string,
): void {
  const mail: Mail = { id: uid(), a, sujet, corps, lien, date: now.toISOString() };
  db.mails.push(mail);
  if (db.mails.length > 100) db.mails.splice(0, db.mails.length - 100);
}
