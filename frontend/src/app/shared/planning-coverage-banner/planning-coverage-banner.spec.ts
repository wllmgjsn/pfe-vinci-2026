import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PlanningCoverageBanner } from './planning-coverage-banner';

describe('Bandeau de couverture du planning', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [PlanningCoverageBanner],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(coverage: object): Promise<HTMLElement> {
    const fixture = TestBed.createComponent(PlanningCoverageBanner);
    fixture.detectChanges();
    http.expectOne('/api/planning/coverage').flush(coverage);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('avertit l’admin quand le planning ne couvre pas 3 mois', async () => {
    const element = await render({ coveredUntil: '2027-02-04', requiredUntil: '2027-04-15', isSufficient: false });

    expect(element.querySelector('[role="status"]')?.textContent).toContain(
      'Les séances s’arrêtent le 04/02/2027 : après cette date, les clients ne peuvent plus réserver.',
    );
    expect(element.querySelector('svg')?.getAttribute('aria-hidden')).toBe('true');
    const link = element.querySelector('a') as HTMLAnchorElement;
    expect(link.textContent?.trim()).toBe('Générer le planning');
    expect(link.getAttribute('href')).toBe('/gestion/planning?onglet=planning');
  });

  it('signale qu’aucune séance n’est générée', async () => {
    const element = await render({ coveredUntil: null, requiredUntil: '2027-04-15', isSufficient: false });

    expect(element.querySelector('[role="status"]')?.textContent).toContain(
      'Aucune séance n’est générée : les clients ne peuvent pas réserver.',
    );
  });

  it('n’affiche rien quand le planning couvre 3 mois', async () => {
    const element = await render({ coveredUntil: '2027-04-20', requiredUntil: '2027-04-15', isSufficient: true });

    expect(element.querySelector('[role="status"]')).toBeNull();
  });
});
