import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { UserProfileCreationForm } from './create-profile';

describe('UserProfileCreationForm', () => {
  let fixture: ComponentFixture<UserProfileCreationForm>;
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [UserProfileCreationForm],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(UserProfileCreationForm);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('navigates to the new client profile when creation succeeds', async () => {
    const form = fixture.nativeElement.querySelector('form') as HTMLFormElement;
    fill(form);
    form.dispatchEvent(new Event('submit', { cancelable: true }));

    http.expectOne({ method: 'POST', url: '/api/clients' }).flush(
      { id: 42, firstName: 'Camille', lastName: 'Dupont', email: 'camille@example.com' },
      { status: 201, statusText: 'Created' },
    );
    await fixture.whenStable();

    expect(router.navigateByUrl).toHaveBeenCalledWith('/clients/42');
  });

  it('does not navigate when the email already belongs to a client', async () => {
    const form = fixture.nativeElement.querySelector('form') as HTMLFormElement;
    fill(form);
    form.dispatchEvent(new Event('submit', { cancelable: true }));

    http.expectOne({ method: 'POST', url: '/api/clients' }).flush(
      { id: 42, firstName: 'Camille', lastName: 'Dupont', email: 'camille@example.com' },
      { status: 200, statusText: 'OK' },
    );
    await fixture.whenStable();

    expect(router.navigateByUrl).not.toHaveBeenCalled();
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="status"]')?.textContent)
      .toContain('Cet e-mail existe déjà');
  });

  function fill(form: HTMLFormElement): void {
    for (const [name, value] of Object.entries({
      firstName: 'Camille',
      lastName: 'Dupont',
      email: 'camille@example.com',
    })) {
      const input = form.elements.namedItem(name) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
  }
});
