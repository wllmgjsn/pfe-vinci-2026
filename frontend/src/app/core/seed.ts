/** Données de démonstration. Les formules et horaires sont fictifs. */
import { addDays, iso, weekday } from './dates';
import { Abonnement, Db, User } from './models';
import { synchroniserSeances } from './planning';
import { CAPACITE_DEFAUT, finValidite, inscrits } from './rules';

export const MOT_DE_PASSE_DEMO = 'demo1234';

export function seed(now: Date): Db {
  const today = iso(now);
  const user = (
    id: string,
    role: User['role'],
    prenom: string,
    nom: string,
    mail: string,
  ): User => ({ id, role, prenom, nom, mail, motDePasse: MOT_DE_PASSE_DEMO, actif: true });

  const abo = (
    id: string,
    clientId: string,
    debut: string,
    paye: boolean,
    mode: Abonnement['mode'],
  ): Abonnement => ({
    id,
    clientId,
    kind: 'formule',
    nom: '10 séances',
    seances: 10,
    semaines: 5,
    prix: 140,
    debut,
    fin: finValidite(debut, 5),
    mode,
    paye,
    annule: false,
    creeLe: now.toISOString(),
    extensions: [],
  });

  const db: Db = {
    users: [
      user('u-valerie', 'gestionnaire', 'Valérie', 'Gestion', 'gestionnaire@demo.be'),
      user('u-christophe', 'gestionnaire', 'Christophe', 'Gestion', 'christophe@demo.be'),
      user('u-etudiant', 'etudiant', 'Sam', 'Accueil', 'etudiant@demo.be'),
      user('u-client', 'client', 'Camille', 'Dupont', 'client@demo.be'),
      user('u-lea', 'client', 'Léa', 'Martin', 'lea@demo.be'),
      user('u-noah', 'client', 'Noah', 'Lambert', 'noah@demo.be'),
    ],
    formules: [
      { id: 'f5', nom: '5 séances', seances: 5, semaines: 3, prix: 75 },
      { id: 'f10', nom: '10 séances', seances: 10, semaines: 5, prix: 140 },
      { id: 'f20', nom: '20 séances', seances: 20, semaines: 12, prix: 260 },
    ],
    abonnements: [
      abo('a-client', 'u-client', addDays(today, -14), true, 'en-ligne'),
      abo('a-lea', 'u-lea', addDays(today, -7), true, 'en-ligne'),
      abo('a-noah', 'u-noah', today, false, 'cash'),
    ],
    creneaux: [
      { id: 'c1', jour: 1, heure: '18:30', capacite: CAPACITE_DEFAUT },
      { id: 'c2', jour: 2, heure: '09:00', capacite: CAPACITE_DEFAUT },
      { id: 'c3', jour: 3, heure: '19:15', capacite: CAPACITE_DEFAUT },
      { id: 'c4', jour: 4, heure: '18:30', capacite: CAPACITE_DEFAUT },
      { id: 'c5', jour: 6, heure: '10:00', capacite: CAPACITE_DEFAUT },
    ],
    seances: [],
    reservations: [],
    conges: [],
    notifs: [],
    mails: [],
    jetons: [],
  };

  // Séances passées (historique, présences).
  for (let i = 14; i >= 1; i--) {
    const date = addDays(today, -i);
    for (const c of db.creneaux.filter((c) => c.jour === weekday(date))) {
      db.seances.push({
        id: `${c.id}_${date}`,
        creneauId: c.id,
        date,
        heure: c.heure,
        capacite: c.capacite,
        capacitePropre: false,
        statut: 'prevue',
      });
    }
  }
  const passees = [...db.seances];
  synchroniserSeances(db, now);

  const reserver = (clientId: string, abonnementId: string, seanceId: string, statut = 'inscrit') =>
    db.reservations.push({
      id: `r${db.reservations.length + 1}`,
      seanceId,
      clientId,
      abonnementId,
      statut: statut as 'inscrit',
      creeLe: now.toISOString(),
    });

  passees
    .slice(-3)
    .forEach((s, i) => reserver('u-client', 'a-client', s.id, i === 1 ? 'absent' : 'present'));
  const avenir = db.seances.filter((s) => s.date > today && s.statut === 'prevue');
  if (avenir[1]) reserver('u-client', 'a-client', avenir[1].id);
  for (const s of avenir.slice(0, 4)) {
    if (!inscrits(db, s.id).some((r) => r.clientId === 'u-lea')) reserver('u-lea', 'a-lea', s.id);
  }
  return db;
}
