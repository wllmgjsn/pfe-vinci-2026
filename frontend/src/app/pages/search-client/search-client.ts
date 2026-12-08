import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, debounceTime, distinctUntilChanged, map, of, Subject, switchMap, tap } from 'rxjs';
import { ClientApi, ClientSearchResult } from '../../core/client-api.service';

/** UC31 : recherche d'un client par les admins et les étudiants. */
@Component({
  imports: [RouterLink],
  templateUrl: './search-client.html',
  styles: `
    a.carte {
      display: block;
      color: inherit;
      text-decoration: none;
    }
    a.carte:hover {
      border-color: var(--petrole);
    }
  `,
  host: { class: 'account-card' },
})
export class SearchClient {
  private readonly clientApi = inject(ClientApi);
  private readonly queries = new Subject<string>();

  /** null tant qu'aucune recherche n'a abouti. */
  protected readonly results = signal<ClientSearchResult[] | null>(null);
  protected readonly pending = signal(false);
  protected readonly error = signal('');

  constructor() {
    this.queries
      .pipe(
        map((query) => query.trim()),
        debounceTime(300),
        distinctUntilChanged(),
        tap((query) => {
          this.error.set('');
          this.pending.set(query !== '');
        }),
        // switchMap abandonne la réponse d'une saisie dépassée.
        switchMap((query) =>
          query
            ? this.clientApi.search(query).pipe(
                catchError((error: HttpErrorResponse) => {
                  this.error.set(error.status === 401 || error.status === 403
                    ? 'Connectez-vous avec un compte de l’équipe.'
                    : 'La recherche a échoué. Modifiez votre saisie pour réessayer.');
                  return of(null);
                }),
              )
            : of(null),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((results) => {
        this.results.set(results);
        this.pending.set(false);
      });
  }

  protected search(query: string): void {
    this.queries.next(query);
  }
}
