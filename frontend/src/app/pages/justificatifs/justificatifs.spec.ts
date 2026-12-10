import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { Justificatif } from '../../core/justificatif-api.service';
import { Ui } from '../../core/ui.service';
import { Justificatifs } from './justificatifs';

const request: Justificatif = {
  clientId: 7,
  clientName: 'Camille Test',
  sessionId: 21,
  sessionStartsAt: '2026-12-10T09:00:00Z',
  activityType: 'Aquabike',
  comment: 'Commentaire de test',
  hasProof: true,
  proofContentType: 'application/pdf',
  submittedAt: '2026-12-09T12:00:00Z',
  reviewedAt: null,
  accepted: null,
};

describe('Page Justificatifs', () => {
  let fixture: ComponentFixture<Justificatifs>;
  let http: HttpTestingController;
  const ui = { confirmer: vi.fn(), afficher: vi.fn() };

  beforeEach(() => {
    ui.confirmer.mockReset();
    ui.afficher.mockReset();
    TestBed.configureTestingModule({
      imports: [Justificatifs],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: Ui, useValue: ui }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(Justificatifs);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('présente les données reçues et ouvre uniquement les pièces jointes disponibles', async () => {
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('[role=status]')?.textContent).toContain('Chargement');
    load([request, { ...request, sessionId: 22, comment: null, hasProof: false }]);

    expect(page.querySelector('.queue-count strong')?.textContent).toBe('2');
    expect(page.querySelector('.review-card h2')?.textContent).toBe(request.clientName);
    expect(page.querySelector('time')?.getAttribute('datetime')).toBe(request.sessionStartsAt);
    expect(page.querySelectorAll('.proof-button')).toHaveLength(1);
    expect(page.textContent).toContain('Aucun fichier joint.');
    expect(page.textContent).toContain('Aucun commentaire.');

    (page.querySelector('.proof-button') as HTMLButtonElement).click();
    const proof = http.expectOne({ method: 'GET', url: '/api/justificatifs/7/21/proof' });
    expect(proof.request.responseType).toBe('blob');
    proof.flush(new Blob(), { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(ui.afficher).toHaveBeenCalledWith("Le fichier n’est plus disponible.", true);
  });

  it('garde la confirmation et actualise la file après une décision enregistrée', async () => {
    load([request]);
    const page = fixture.nativeElement as HTMLElement;
    ui.confirmer.mockResolvedValueOnce(false).mockResolvedValueOnce(true);
    (page.querySelector('.reject-button') as HTMLButtonElement).click();
    await Promise.resolve();
    expect(ui.confirmer).toHaveBeenCalledWith(expect.stringContaining('Refuser'), true);
    http.expectNone('/api/justificatifs/7/21/decision');

    (page.querySelector('.accept-button') as HTMLButtonElement).click();
    await Promise.resolve();
    fixture.detectChanges();
    expect(ui.confirmer).toHaveBeenCalledWith(expect.stringContaining('Accepter'), false);
    expect(page.querySelector('.review-card')?.getAttribute('aria-busy')).toBe('true');
    const decision = http.expectOne({ method: 'POST', url: '/api/justificatifs/7/21/decision' });
    expect(decision.request.body).toEqual({ accepted: true });
    decision.flush(null);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.querySelector('.queue-count strong')?.textContent).toBe('0');
    expect(page.querySelector('[role=status]')?.textContent).toContain('Aucun justificatif en attente');
  });

  it('affiche l’erreur de chargement sans afficher de compteur', () => {
    http.expectOne('/api/justificatifs?pending=true')
      .flush(null, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Impossible de charger');
    expect(page.querySelector('.queue-count')).toBeNull();
  });

  function load(items: Justificatif[]): void {
    http.expectOne({ method: 'GET', url: '/api/justificatifs?pending=true' }).flush(items);
    fixture.detectChanges();
  }
});
