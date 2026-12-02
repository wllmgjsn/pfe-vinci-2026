export type Role = 'client' | 'etudiant' | 'gestionnaire';

export interface User {
  id: string;
  role: Role;
  prenom: string;
  nom: string;
  mail: string;
  /** Démo uniquement : un vrai backend ne stocke jamais un mot de passe en clair. */
  motDePasse: string;
  dateNaissance?: string;
  adresse?: string;
  actif: boolean;
}

export interface Formule {
  id: string;
  nom: string;
  seances: number;
  semaines: number;
  prix: number;
}

export type ModePaiement = 'en-ligne' | 'cash';

/** Un abonnement, ou une séance unique (kind = 'unique', 1 crédit). */
export interface Abonnement {
  id: string;
  clientId: string;
  kind: 'formule' | 'unique';
  nom: string;
  seances: number;
  semaines: number;
  prix: number;
  debut: string;
  fin: string;
  mode: ModePaiement;
  paye: boolean;
  annule: boolean;
  /** Abonnement derrière lequel celui-ci attend (R5). */
  precedentId?: string;
  creeLe: string;
  extensions: { date: string; ancienneFin: string; nouvelleFin: string; motif: string }[];
}

/** Créneau hebdomadaire récurrent. jour : 1 = lundi … 7 = dimanche. */
export interface Creneau {
  id: string;
  jour: number;
  heure: string;
  capacite: number;
}

export type StatutSeance = 'prevue' | 'annulee' | 'conge' | 'supprimee';

export interface Seance {
  id: string;
  creneauId: string;
  date: string;
  heure: string;
  capacite: number;
  /** true si la capacité a été fixée sur cette séance précise (UC14). */
  capacitePropre: boolean;
  statut: StatutSeance;
  motifAnnulation?: string;
}

export type StatutReservation = 'inscrit' | 'present' | 'absent' | 'annulee' | 'annulee-tard';

export interface Reservation {
  id: string;
  seanceId: string;
  clientId: string;
  /** null : ajout forcé par le gestionnaire, sans débit (R12). */
  abonnementId: string | null;
  statut: StatutReservation;
  creeLe: string;
  annuleeLe?: string;
  motif?: string;
}

export interface Conge {
  id: string;
  debut: string;
  fin: string;
  libelle: string;
}

export interface Notif {
  id: string;
  userId: string;
  date: string;
  titre: string;
  message: string;
  lue: boolean;
}

/** Mail simulé (aucun envoi réel sans backend). */
export interface Mail {
  id: string;
  a: string;
  date: string;
  sujet: string;
  corps: string;
  lien?: string;
}

export interface Db {
  users: User[];
  formules: Formule[];
  abonnements: Abonnement[];
  creneaux: Creneau[];
  seances: Seance[];
  reservations: Reservation[];
  conges: Conge[];
  notifs: Notif[];
  mails: Mail[];
  jetons: { jeton: string; userId: string; expire: string }[];
}
