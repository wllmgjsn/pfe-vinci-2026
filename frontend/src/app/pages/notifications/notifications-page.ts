import { DatePipe } from '@angular/common';
import { afterNextRender, Component, computed, effect, inject, Injector } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { map } from 'rxjs';
import { Notifications } from '../../core/notifications.service';

/** Every notification of the signed-in user, the one clicked in the bell highlighted. */
@Component({
  imports: [DatePipe],
  templateUrl: './notifications-page.html',
  styleUrl: './notifications-page.css',
})
export class NotificationsPage {
  private readonly injector = inject(Injector);
  private scrolledTo: number | null = null;
  protected readonly notifications = inject(Notifications);
  protected readonly selectedId = toSignal(
    inject(ActivatedRoute).queryParamMap.pipe(map((params) => Number(params.get('id')) || null)),
    { initialValue: null },
  );
  protected readonly empty = computed(
    () => !this.notifications.loading() && this.notifications.items().length === 0,
  );

  constructor() {
    // Scroll to the selected notification once it is on the page, once per selection.
    effect(() => {
      const id = this.selectedId();
      const isListed = this.notifications.items().some((item) => item.id === id);
      if (!id || !isListed || id === this.scrolledTo) return;

      this.scrolledTo = id;
      afterNextRender(
        () => document.getElementById(`notification-${id}`)?.scrollIntoView({ block: 'center' }),
        { injector: this.injector },
      );
    });
  }
}
