/** UC01, UC02, UC23, UC25, UC34 à UC37. */
import { computed, inject, Injectable, signal } from '@angular/core';
import { addDays, iso } from './dates';
import { Db, Role, User } from './models';
import { envoyerMail, ErreurMetier, Store, uid } from './store';

const SESSION = 'kineline.session';

export const STAFF: Role[] = ['etudiant', 'gestionnaire'];
export const TOUS: Role[] = ['client', 'etudiant', 'gestionnaire'];

export type Profil = Pick<User, 'prenom' | 'nom' | 'mail' | 'dateNaissance' | 'adresse'>;

const normaliser = (mail: string) => mail.trim().toLowerCase();

const trouverParMail = (db: Db, mail: string) => db.users.find((u) => u.mail === normaliser(mail));

function exigerChamps(p: Pick<User, 'prenom' | 'nom' | 'mail'>): void {
  if (!p.prenom.trim() || !p.nom.trim()) throw new ErreurMetier('Nom et prénom sont obligatoires.');
  if (!/^\S+@\S+\.\S+$/.test(p.mail.trim())) throw new ErreurMetier('Adresse mail invalide.');
}

function exigerMotDePasse(mdp: string): void {
  if (mdp.length < 8) throw new ErreurMetier('Le mot de passe doit faire au moins 8 caractères.');
}

@Injectable({ providedIn: 'root' })
export class Auth {
  private readonly store = inject(Store);
  private readonly userId = signal<string | null>(sessionStorage.getItem(SESSION));

  readonly user = computed(
    () => this.store.db().users.find((u) => u.id === this.userId() && u.actif) ?? null,
  );
  readonly role = computed(() => this.user()?.role ?? null);

  /** UC37 : toute action sensible vérifie le rôle. */
  exiger(...roles: Role[]): User {
    const user = this.user();
    if (!user || !roles.includes(user.role)) throw new ErreurMetier('Action non autorisée.');
    return user;
  }

  a(...roles: Role[]): boolean {
    const role = this.role();
    return role !== null && roles.includes(role);
  }

  accueil(): string {
    return this.a(...STAFF) ? '/equipe/seances' : '/horaire';
  }

  connecter(mail: string, motDePasse: string): void {
    const user = trouverParMail(this.store.db(), mail);
    if (!user || user.motDePasse !== motDePasse || !user.actif) {
      throw new ErreurMetier('Identifiants incorrects.');
    }
    this.ouvrir(user.id);
  }

  deconnecter(): void {
    sessionStorage.removeItem(SESSION);
    this.userId.set(null);
  }

  creerCompte(profil: Profil, motDePasse: string): void {
    exigerChamps(profil);
    exigerMotDePasse(motDePasse);
    const id = this.store.transaction((db) => this.ajouterUser(db, profil, 'client', motDePasse));
    this.ouvrir(id);
  }

  /** UC23 : renvoie le client existant si le mail est déjà utilisé. */
  creerProfilClient(profil: Profil): { id: string; existant: boolean } {
    this.exiger(...STAFF);
    exigerChamps(profil);
    return this.store.transaction((db) => {
      const deja = trouverParMail(db, profil.mail);
      if (deja) {
        if (deja.role !== 'client')
          throw new ErreurMetier('Ce mail appartient à un membre de l’équipe.');
        return { id: deja.id, existant: true };
      }
      const id = this.ajouterUser(db, profil, 'client', uid() + uid());
      this.envoyerLien(db, id, 'Choisissez votre mot de passe');
      return { id, existant: false };
    });
  }

  creerEtudiant(prenom: string, nom: string, mail: string): void {
    this.exiger('gestionnaire');
    exigerChamps({ prenom, nom, mail });
    this.store.transaction((db) => {
      const id = this.ajouterUser(db, { prenom, nom, mail }, 'etudiant', uid() + uid());
      this.envoyerLien(db, id, 'Votre accès étudiant : choisissez un mot de passe');
    });
  }

  activerEtudiant(id: string, actif: boolean): void {
    this.exiger('gestionnaire');
    this.store.transaction((db) => {
      const u = db.users.find((u) => u.id === id && u.role === 'etudiant');
      if (!u) throw new ErreurMetier('Compte étudiant introuvable.');
      u.actif = actif;
    });
  }

  modifierProfil(profil: Profil): void {
    const moi = this.exiger(...TOUS);
    exigerChamps(profil);
    this.store.transaction((db) => {
      const autre = trouverParMail(db, profil.mail);
      if (autre && autre.id !== moi.id) throw new ErreurMetier('Ce mail est déjà utilisé.');
      Object.assign(
        db.users.find((u) => u.id === moi.id)!,
        {
          ...profil,
          mail: normaliser(profil.mail),
        },
      );
    });
  }

  /** UC36 : ne révèle pas si le mail existe. */
  demanderReinitialisation(mail: string): void {
    this.store.transaction((db) => {
      const u = trouverParMail(db, mail);
      if (u?.actif) this.envoyerLien(db, u.id, 'Réinitialisation de votre mot de passe');
    });
  }

  choisirMotDePasse(jeton: string, motDePasse: string): void {
    exigerMotDePasse(motDePasse);
    this.store.transaction((db) => {
      const j = db.jetons.find((j) => j.jeton === jeton && j.expire >= iso(this.store.now()));
      const u = j && db.users.find((u) => u.id === j.userId);
      if (!u) throw new ErreurMetier('Lien invalide ou expiré.');
      u.motDePasse = motDePasse;
      db.jetons = db.jetons.filter((x) => x.userId !== u.id);
    });
  }

  private ouvrir(id: string): void {
    sessionStorage.setItem(SESSION, id);
    this.userId.set(id);
  }

  private ajouterUser(db: Db, p: Profil, role: Role, motDePasse: string): string {
    if (trouverParMail(db, p.mail)) throw new ErreurMetier('Ce mail est déjà utilisé.');
    const id = uid();
    db.users.push({ ...p, id, role, motDePasse, mail: normaliser(p.mail), actif: true });
    return id;
  }

  private envoyerLien(db: Db, userId: string, sujet: string): void {
    const jeton = uid() + uid();
    db.jetons.push({ jeton, userId, expire: addDays(iso(this.store.now()), 2) });
    const mail = db.users.find((u) => u.id === userId)!.mail;
    envoyerMail(db, mail, sujet, 'Ce lien est valable 2 jours.', this.store.now(), jeton);
  }
}
