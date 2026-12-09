import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Justificatif, JustificatifApi } from '../../core/justificatif-api.service';
import { Ui } from '../../core/ui.service';

@Component({
  imports: [DatePipe],
  templateUrl: './justificatifs.html',
  styleUrl: './justificatifs.css',
})
export class Justificatifs implements OnInit {
  private readonly api = inject(JustificatifApi);
  private readonly ui = inject(Ui);

  protected readonly items = signal<Justificatif[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly busyKey = signal<string | null>(null);

  ngOnInit(): void {
    this.api.listPending().subscribe({
      next: (items) => {
        this.items.set(items);
        this.loading.set(false);
      },
      error: () => {
        this.loading.set(false);
        this.error.set('Impossible de charger les justificatifs. Réessayez dans un instant.');
      },
    });
  }

  protected key(item: Justificatif): string {
    return `${item.clientId}-${item.sessionId}`;
  }

  protected async openProof(item: Justificatif): Promise<void> {
    try {
      const blob = await firstValueFrom(this.api.proof(item));
      const url = URL.createObjectURL(blob);
      window.open(url, '_blank', 'noopener');
      // Laisse à l'onglet le temps de charger le fichier avant de libérer l'URL.
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch {
      this.ui.afficher('Le fichier n’est plus disponible.', true);
    }
  }

  protected async decide(item: Justificatif, accepted: boolean): Promise<void> {
    if (this.busyKey() !== null) return;

    const question = accepted
      ? `Accepter le justificatif de ${item.clientName} ? Une séance lui sera restituée.`
      : `Refuser le justificatif de ${item.clientName} ? Aucune séance ne lui sera restituée.`;
    if (!(await this.ui.confirmer(question, !accepted))) return;

    this.busyKey.set(this.key(item));
    try {
      await firstValueFrom(this.api.decide(item, accepted));
      this.items.update((items) => items.filter((entry) => this.key(entry) !== this.key(item)));
      this.ui.afficher(accepted ? 'Justificatif accepté. La séance a été restituée.' : 'Justificatif refusé.');
    } catch (error) {
      const message = error instanceof HttpErrorResponse && typeof error.error?.error === 'string'
        ? error.error.error
        : 'Impossible d’enregistrer la décision. Réessayez dans un instant.';
      this.ui.afficher(message, true);
    } finally {
      this.busyKey.set(null);
    }
  }
}
