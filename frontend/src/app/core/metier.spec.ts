import { TestBed } from '@angular/core/testing';
import { Auth } from './auth.service';
import { Booking } from './booking.service';
import { addDays, jourFerie, toDate } from './dates';
import { Seance } from './models';
import {
  inscrits,
  limiteAnnulation,
  placesRestantes,
  seancesRestantes,
  statutAbonnement,
} from './rules';
import { Schedule } from './schedule.service';
import { CLOCK, Store } from './store';
import { Subscriptions } from './subscription.service';

// Lundi 2 mars 2026 à 08:00.
const DEPART = toDate('2026-03-02', '08:00');

describe('Règles métier', () => {
  let now: Date;
  let store: Store;
  let auth: Auth;
  let booking: Booking;
  let schedule: Schedule;
  let abos: Subscriptions;

  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    now = DEPART;
    TestBed.configureTestingModule({ providers: [{ provide: CLOCK, useValue: () => now }] });
    store = TestBed.inject(Store);
    auth = TestBed.inject(Auth);
    booking = TestBed.inject(Booking);
    schedule = TestBed.inject(Schedule);
    abos = TestBed.inject(Subscriptions);
  });

  const connecter = (qui: string) => auth.connecter(`${qui}@demo.be`, 'demo1234');
  const seance = (date: string, heure: string): Seance =>
    store.db().seances.find((s) => s.date === date && s.heure === heure)!;
  const abo = (id: string) => store.db().abonnements.find((a) => a.id === id)!;
  const restantes = (id: string) => seancesRestantes(store.db(), abo(id));
  const maReservation = (seanceId: string) =>
    store.db().reservations.find((r) => r.seanceId === seanceId && r.clientId === 'u-client')!;
  const nouveauClient = () =>
    auth.creerCompte({ prenom: 'Ana', nom: 'Test', mail: 'ana@demo.be' }, 'motdepasse');

  it('R8 : limite d’annulation selon cours du matin ou du soir', () => {
    expect(limiteAnnulation(seance('2026-03-10', '09:00'))).toEqual(toDate('2026-03-09', '20:00'));
    expect(limiteAnnulation(seance('2026-03-09', '18:30'))).toEqual(toDate('2026-03-09', '12:00'));
  });

  it('R10 : jours fériés belges et mobiles', () => {
    expect(jourFerie('2026-07-21')).toBe('Fête nationale');
    expect(jourFerie('2026-04-06')).toBe('Lundi de Pâques');
    expect(jourFerie('2026-05-14')).toBe('Ascension');
    expect(store.db().seances.some((s) => s.date === '2026-04-06')).toBe(false);
  });

  it('R3 : une annulation dans les délais rend la séance, hors délai non', () => {
    connecter('client');
    const avant = restantes('a-client');
    const s = seance('2026-03-09', '18:30');
    booking.reserver(s.id);
    expect(restantes('a-client')).toBe(avant - 1);
    booking.annuler(maReservation(s.id).id);
    expect(restantes('a-client')).toBe(avant);

    const ceSoir = seance('2026-03-02', '18:30');
    booking.reserver(ceSoir.id);
    now = toDate('2026-03-02', '13:00');
    booking.annuler(maReservation(ceSoir.id).id);
    expect(restantes('a-client')).toBe(avant - 1);
    expect(maReservation(ceSoir.id).statut).toBe('annulee-tard');
  });

  it('R1 : la capacité tient, seul le gestionnaire la dépasse (R12)', () => {
    const s = seance('2026-03-05', '18:30');
    connecter('gestionnaire');
    schedule.fixerCapacite(s.id, inscrits(store.db(), s.id).length || 1);
    if (placesRestantes(store.db(), seance(s.date, s.heure))) {
      booking.ajouterClient(s.id, 'u-noah', 'sans-debit');
    }
    connecter('client');
    expect(() => booking.reserver(s.id)).toThrow('Séance complète');
    connecter('etudiant');
    expect(() => booking.ajouterClient(s.id, 'u-client', 'abonnement')).toThrow('Séance complète');
    connecter('gestionnaire');
    booking.ajouterClient(s.id, 'u-client', 'abonnement');
    expect(maReservation(s.id).statut).toBe('inscrit');
  });

  it('R9 : un abonnement cash ne permet de réserver qu’après validation', () => {
    nouveauClient();
    abos.acheter('f10', 'cash');
    const s = seance('2026-03-05', '18:30');
    expect(() => booking.reserver(s.id)).toThrow('Aucun abonnement valide');
    const id = store.db().abonnements.at(-1)!.id;
    connecter('etudiant');
    abos.validerCash(id);
    auth.connecter('ana@demo.be', 'motdepasse');
    booking.reserver(s.id);
    expect(restantes(id)).toBe(9);
  });

  it('R5 : l’abonnement acheté à l’avance démarre quand le précédent est épuisé', () => {
    nouveauClient();
    abos.acheter('f5', 'en-ligne');
    abos.acheter('f5', 'en-ligne');
    const [premier, second] = store
      .db()
      .abonnements.slice(-2)
      .map((a) => a.id);
    expect(abo(second).debut).toBe(addDays(abo(premier).fin, 1));
    expect(statutAbonnement(store.db(), abo(second), now)).toBe('a-venir');

    const cinq = store
      .db()
      .seances.filter((s) => s.date >= '2026-03-02' && s.date <= abo(premier).fin)
      .slice(0, 5);
    booking.planifier(cinq.map((s) => s.id));
    expect(restantes(premier)).toBe(0);
    expect(abo(second).debut).toBe('2026-03-02');
  });

  it('UC09 : réserve dans l’ordre chronologique jusqu’à épuisement', () => {
    nouveauClient();
    abos.acheter('f5', 'en-ligne');
    const ids = store
      .db()
      .seances.filter((s) => s.date >= '2026-03-02')
      .slice(0, 7)
      .map((s) => s.id);
    const { reservees, refusees } = booking.planifier([...ids].reverse());
    expect(reservees.map((s) => s.id)).toEqual(ids.slice(0, 5));
    expect(refusees.length).toBe(2);
  });

  it('UC08 : une séance unique impayée annulée à temps ne reste pas à encaisser', () => {
    nouveauClient();
    const s = seance('2026-03-05', '18:30');
    booking.reserverSeanceUnique(s.id, 'cash');
    const r = store.db().reservations.at(-1)!;
    booking.annuler(r.id);
    expect(abo(r.abonnementId!).annule).toBe(true);
  });

  it('UC15 / UC30 : un congé désinscrit et rend la séance, sa suppression rouvre', () => {
    connecter('client');
    const s = seance('2026-03-09', '18:30');
    booking.reserver(s.id);
    const avant = restantes('a-client');
    connecter('gestionnaire');
    schedule.ajouterConge('2026-03-09', '2026-03-09', 'Entretien');
    expect(seance(s.date, s.heure).statut).toBe('conge');
    expect(restantes('a-client')).toBe(avant + 1);
    expect(store.db().notifs.some((n) => n.userId === 'u-client')).toBe(true);
    schedule.supprimerConge(store.db().conges[0].id);
    expect(seance(s.date, s.heure).statut).toBe('prevue');
  });

  it('UC16 : une séance annulée rend les crédits et reste annulée', () => {
    connecter('client');
    const s = seance('2026-03-09', '18:30');
    const avant = restantes('a-client');
    booking.reserver(s.id);
    connecter('gestionnaire');
    schedule.annulerSeance(s.id, 'Chlore');
    expect(restantes('a-client')).toBe(avant);
    expect(seance(s.date, s.heure).statut).toBe('annulee');
  });

  it('UC13 : déplacer un créneau désinscrit et génère les nouvelles séances', () => {
    connecter('client');
    const s = seance('2026-03-09', '18:30');
    booking.reserver(s.id);
    connecter('gestionnaire');
    schedule.enregistrerCreneau('c1', 1, '17:00', 16);
    expect(maReservation(s.id).statut).toBe('annulee');
    expect(seance('2026-03-09', '17:00').statut).toBe('prevue');
  });

  it('UC37 : les actions de gestion sont refusées aux autres rôles', () => {
    connecter('etudiant');
    expect(() => schedule.ajouterConge('2026-03-09', '2026-03-09', 'x')).toThrow('non autorisée');
    expect(() => booking.retirer('r1')).toThrow('non autorisée');
    connecter('client');
    expect(() => abos.validerCash('a-noah')).toThrow('non autorisée');
  });

  it('UC25 : un compte étudiant désactivé ne peut plus se connecter', () => {
    connecter('gestionnaire');
    auth.activerEtudiant('u-etudiant', false);
    expect(() => connecter('etudiant')).toThrow('Identifiants incorrects');
  });
});
