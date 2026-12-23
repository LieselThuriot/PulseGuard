import { Component, ChangeDetectionStrategy, input, output, signal, OnInit, inject } from '@angular/core';
import { DatePipe } from '@angular/common';
import { NgbTooltip } from '@ng-bootstrap/ng-bootstrap';
import { NotificationService } from '../../../../services/notification.service';
import { PulseDetailService } from '../../../../services/pulse-detail.service';
import { PulseDetailItem } from '../../../../models/pulse-overview.model';
import { PulseStates, STATE_CSS_CLASSES } from '../../../../models/pulse-states.enum';
import { LoadingSpinnerComponent } from '../../../../components/loading-spinner/loading-spinner.component';
import { formatDurationBetween } from '../../../../utils/duration.util';

@Component({
  selector: 'app-log-entries',
  imports: [LoadingSpinnerComponent, DatePipe, NgbTooltip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './log-entries.component.html',
})
export class LogEntriesComponent implements OnInit {
  readonly pulseId = input.required<string>();
  readonly closed = output<void>();

  readonly loading = signal(true);
  readonly entries = signal<PulseDetailItem[]>([]);
  readonly continuationToken = signal<string | undefined>(undefined);
  readonly hasMore = signal(false);

  private readonly detailService = inject(PulseDetailService);
  private readonly notifications = inject(NotificationService);

  ngOnInit(): void {
    this.loadEntries();
  }

  loadMore(): void {
    this.loadEntries(this.continuationToken());
  }

  getBadgeClass(state: PulseStates): string {
    return STATE_CSS_CLASSES[state] ?? 'text-bg-secondary';
  }

  formatDuration(from?: string, to?: string): string {
    return formatDurationBetween(from, to, {
      subSecond: true,
      includeDays: false,
      omitZeroSecondary: false,
    });
  }

  onClose(): void {
    this.closed.emit();
  }

  copy(value: string): void {
    navigator.clipboard.writeText(value);
    this.notifications.success('Copied to clipboard.');
  }

  truncate(value: string, limit = 500): string {
    return value.length > limit ? value.slice(0, limit) + '…' : value;
  }

  private loadEntries(token?: string): void {
    this.loading.set(true);
    this.detailService.getLogs(this.pulseId(), token).subscribe({
      next: (result) => {
        const existing = token ? this.entries() : [];

        // Fill gaps with Unknown entries
        const items = result.items ?? [];
        const filled: PulseDetailItem[] = [];
        for (let i = 0; i < items.length; i++) {
          filled.push(items[i]);
          if (i < items.length - 1 && items[i].to && items[i + 1].from) {
            const gapStart = new Date(items[i].to!).getTime();
            const gapEnd = new Date(items[i + 1].from!).getTime();
            if (gapEnd - gapStart > 60000) {
              filled.push({
                state: PulseStates.Unknown,
                from: items[i].to,
                to: items[i + 1].from,
                message: 'No data available',
              });
            }
          }
        }

        this.entries.set([...existing, ...filled]);
        this.continuationToken.set(result.continuationToken);
        this.hasMore.set(!!result.continuationToken);
        this.loading.set(false);
      },
      error: () => this.loading.set(false),
    });
  }
}
