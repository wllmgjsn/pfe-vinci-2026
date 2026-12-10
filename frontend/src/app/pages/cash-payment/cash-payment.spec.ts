import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CashPayment } from './cash-payment';

describe('Vente au comptoir', () => {
  let fixture: ComponentFixture<CashPayment>;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [CashPayment],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('place les packs mixtes dans une rubrique dédiée et affiche leur répartition', async () => {
    fixture = TestBed.createComponent(CashPayment);
    fixture.detectChanges();
    http.expectOne('/api/subscription-plans/all').flush([
      {
        id: 1,
        activityType: 'Aquabike',
        name: '10 séances Aquabike',
        sessionCount: 10,
        validityDuration: 15,
        durationUnit: 'Week',
        price: 140,
      },
      {
        id: 2,
        activityType: 'Aquabike',
        secondaryActivityType: 'Aquapower',
        secondarySessionCount: 5,
        name: '5 Aquabike + 5 Aquapower',
        sessionCount: 10,
        validityDuration: 15,
        durationUnit: 'Week',
        price: 130,
      },
    ]);
    http.expectOne('/api/sessions').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const sections = Array.from(page.querySelectorAll('section'));
    const mixedSection = sections.find((section) =>
      section.querySelector('h2')?.textContent?.includes('Packs mixtes'),
    );

    expect(mixedSection).toBeDefined();
    expect(mixedSection?.textContent).toContain('5 Aquabike + 5 Aquapower');
    expect(mixedSection?.textContent).toContain('Répartition');
  });
});
