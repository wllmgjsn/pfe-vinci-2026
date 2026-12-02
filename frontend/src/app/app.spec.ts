import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { App } from './app';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
  });

  it('affiche le titre du formulaire', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('h1')?.textContent).toContain('Créer un compte');
  });

  it('confirme la création puis affiche le refus si le même e-mail est réutilisé', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    const form = page.querySelector('form')!;
    const http = TestBed.inject(HttpTestingController);
    const email = 'client@example.com';

    const fields = {
      firstName: 'Camille',
      lastName: 'Dupont',
      birthDate: '2000-01-01',
      address: 'Rue du Centre 1',
      email,
      password: 'mot-de-passe',
    };
    for (const [name, value] of Object.entries(fields)) {
      const input = form.elements.namedItem(name) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }

    const submit = () => {
      form.dispatchEvent(new Event('submit', { cancelable: true }));
      const request = http.expectOne({ method: 'POST', url: 'http://localhost:5066/api/auth/register' });
      expect(request.request.body.email).toBe(email);
      return request;
    };

    submit().flush({ id: 1, email, role: 'Client' }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Ton compte a bien été créé.');

    const password = form.elements.namedItem('password') as HTMLInputElement;
    password.value = fields.password;
    password.dispatchEvent(new Event('input'));
    submit().flush(
      { error: 'Cette adresse e-mail est déjà utilisée.' },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    expect(page.querySelector('[role="status"].error')?.textContent).toContain(
      'Cette adresse e-mail est déjà utilisée.',
    );
  });
});
