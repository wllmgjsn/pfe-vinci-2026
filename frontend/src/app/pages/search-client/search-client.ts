import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, debounceTime, distinctUntilChanged, map, of, Subject, switchMap, tap } from 'rxjs';
import { ClientApi, ClientSearchResult } from '../../core/client-api.service';

/** UC31: client search for admins and students. */
@Component({
  imports: [RouterLink],
  templateUrl: './search-client.html',
  styleUrl: './search-client.css',
  host: { class: 'account-card' },
})
export class SearchClient {
  private readonly clientApi = inject(ClientApi);
  private readonly queries = new Subject<string>();

  /** null tant qu'aucune recherche n'a abouti. */
  protected readonly results = signal<ClientSearchResult[] | null>(null);
  protected readonly pending = signal(false);
  protected readonly error = signal('');
  /** Shows the clear button once something is typed. */
  protected readonly hasQuery = signal(false);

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
        // switchMap discards the response for an outdated search query.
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
    this.hasQuery.set(query !== '');
    this.queries.next(query);
  }

  protected clear(input: HTMLInputElement): void {
    input.value = '';
    this.search('');
    input.focus();
  }

  protected initials(client: ClientSearchResult): string {
    return (client.firstName.charAt(0) + client.lastName.charAt(0)) || '?';
  }

  /** Spreads the dashboard's three gradients across clients, always the same one for a given client. */
  protected tint(id: number): string {
    return ['petrole', 'lagon', 'profond'][id % 3];
  }
}
