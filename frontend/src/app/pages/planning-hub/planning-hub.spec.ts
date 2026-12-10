import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { PlanningHub } from './planning-hub';

describe('Page Planning', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'gestion/planning', component: PlanningHub }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
  });

  it('ouvre l’onglet de génération avec ?onglet=planning', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/gestion/planning?onglet=planning');

    const selected = harness.routeNativeElement?.querySelector('[role="tab"][aria-selected="true"]');
    expect(selected?.textContent?.trim()).toBe('Planning des séances');
  });
});
