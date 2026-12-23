import { Injectable, OnDestroy, signal, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { retry, Subscription, timer } from 'rxjs';
import { PulseOverviewGroup } from '../models/pulse-overview.model';

@Injectable({ providedIn: 'root' })
export class PulseService implements OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly retryConfig = { count: 1, delay: (_err: unknown, retryCount: number) => timer(retryCount * 1000) } as const;
  private overviewSub: Subscription | null = null;

  readonly overview = signal<PulseOverviewGroup[]>([]);
  readonly selectedPulseId = signal<string | null>(null);
  readonly filterUnhealthy = signal(false);
  readonly loading = signal(false);

  loadOverview(): void {
    this.overviewSub?.unsubscribe();
    this.loading.set(true);
    this.overviewSub = this.http.get<PulseOverviewGroup[]>('api/1.0/pulses')
      .pipe(retry(this.retryConfig))
      .subscribe({
        next: (data) => {
          const sorted = [...data]
            .sort((a, b) => {
              if (a.group === '') return 1;
              if (b.group === '') return -1;
              return a.group.localeCompare(b.group);
            })
            .map((g) => ({
              ...g,
              items: [...g.items].sort((a, b) => a.name.localeCompare(b.name)),
            }));
          this.overview.set(sorted);
          this.loading.set(false);
        },
        error: () => this.loading.set(false),
      });
  }

  ngOnDestroy(): void {
    this.overviewSub?.unsubscribe();
  }

  selectPulse(id: string): void {
    this.selectedPulseId.set(id);
  }

  deselectPulse(): void {
    this.selectedPulseId.set(null);
  }

  toggleFilter(): void {
    this.filterUnhealthy.update((v) => !v);
  }
}
