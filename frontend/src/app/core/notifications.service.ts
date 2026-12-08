import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';

export interface AppNotification {
  id: number;
  message: string;
  createdAt: string;
}

interface MyNotifications {
  userId: number;
  items: AppNotification[];
}

/** Notifications of the signed-in user, shared by the bell and the page. */
@Injectable({ providedIn: 'root' })
export class Notifications {
  private readonly http = inject(HttpClient);
  private userId: number | null = null;

  readonly items = signal<AppNotification[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  /** Last time the bell was opened, stored per user in this browser only. */
  private readonly seenAt = signal<string | null>(null);
  /** Previous seenAt, kept while the bell shows what was new. Undefined: nothing to highlight. */
  private readonly newSince = signal<string | null | undefined>(undefined);

  readonly unreadCount = computed(() => {
    const seenAt = this.seenAt();
    return this.items().filter((item) => !seenAt || item.createdAt > seenAt).length;
  });

  isNew(item: AppNotification): boolean {
    const since = this.newSince();
    return since !== undefined && (since === null || item.createdAt > since);
  }

  /** `then` runs once the list is up to date. */
  load(then?: () => void): void {
    this.loading.set(true);
    this.http.get<MyNotifications>('/api/notifications/me').subscribe({
      next: ({ userId, items }) => {
        this.userId = userId;
        this.seenAt.set(this.readSeenAt(userId));
        this.items.set(items);
        this.error.set('');
        this.loading.set(false);
        then?.();
      },
      error: () => {
        this.error.set('Les notifications n’ont pas pu être chargées.');
        this.loading.set(false);
      },
    });
  }

  /** Signed out: forget the previous user's notifications. */
  clear(): void {
    this.userId = null;
    this.items.set([]);
    this.seenAt.set(null);
    this.newSince.set(undefined);
  }

  markAllSeen(): void {
    const userId = this.userId;
    const latest = this.items()[0]?.createdAt;
    if (userId === null || !latest) return;

    // Highlight what was new until the next opening.
    this.newSince.set(this.seenAt());
    this.seenAt.set(latest);
    try {
      localStorage.setItem(this.key(userId), latest);
    } catch {
      // Storage unavailable: the badge just comes back after a reload.
    }
  }

  private readSeenAt(userId: number): string | null {
    try {
      return localStorage.getItem(this.key(userId));
    } catch {
      return null;
    }
  }

  private key(userId: number): string {
    return `kineline.notifications-seen.${userId}`;
  }
}