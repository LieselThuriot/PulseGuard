import { Component, ChangeDetectionStrategy, OnInit, DestroyRef, inject, computed, signal, viewChild, ElementRef } from '@angular/core';
import { OVERVIEW_REFRESH_INTERVAL_S, TWELVE_HOURS_MS } from '../../constants';
import { computeViewportTooltipPosition } from '../../utils/tooltip.util';
import { formatDuration } from '../../utils/duration.util';
import { PulseService } from '../../services/pulse.service';
import { PulseOverviewGroupItem } from '../../models/pulse-overview.model';
import { PulseStates, STATE_BORDER_VARS, STATE_LABELS } from '../../models/pulse-states.enum';
import { StatusBadgeComponent } from '../../components/status-badge/status-badge.component';
import { LoadingSpinnerComponent } from '../../components/loading-spinner/loading-spinner.component';
import { computeUptime } from '../../utils/uptime.util';
import { OverviewCard, OverviewCardComponent, TimelineSegment } from './overview-card/overview-card.component';

interface OverviewSection {
  group: string;
  cards: OverviewCard[];
}

@Component({
  selector: 'app-overview',
  imports: [StatusBadgeComponent, LoadingSpinnerComponent, OverviewCardComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './overview.component.html',
  styleUrl: './overview.component.css',
})
export class OverviewComponent implements OnInit {
  private readonly pulseService = inject(PulseService);
  private readonly destroyRef = inject(DestroyRef);

  readonly loading = this.pulseService.loading;
  readonly secondsUntilRefresh = signal(OVERVIEW_REFRESH_INTERVAL_S);
  readonly compact = signal(false);
  readonly activeSegment = signal<{ segment: TimelineSegment; x: number; y: number } | null>(null);

  private readonly segTooltipEl = viewChild<ElementRef<HTMLDivElement>>('segTooltipEl');

  readonly filterMode = signal<'all' | 'incidents' | 'issues'>('all');
  readonly filterHistory = signal(true);

  readonly sections = computed<OverviewSection[]>(() =>
    this.pulseService.overview().map((group) => ({
      group: group.group,
      cards: group.items.map((item) => this.#buildCard(item)),
    })),
  );

  readonly filteredSections = computed<OverviewSection[]>(() => {
    const mode = this.filterMode();
    if (mode === 'all') return this.sections();

    const byHistory = this.filterHistory();
    return this.sections()
      .map((section) => ({
        ...section,
        cards: section.cards.filter((card) => {
          if (byHistory) {
            return mode === 'incidents'
              ? card.incidentCount > 0
              : card.incidentCount > 0 || card.degradedCount > 0;
          }
          return mode === 'incidents'
            ? card.state === PulseStates.Unhealthy || card.state === PulseStates.TimedOut
            : card.state !== PulseStates.Healthy;
        }),
      }))
      .filter((section) => section.cards.length > 0);
  });

  ngOnInit(): void {
    this.pulseService.loadOverview();

    const countdown = setInterval(() => {
      this.secondsUntilRefresh.update((s) => (s > 0 ? s - 1 : 0));
    }, 1_000);

    const refresh = setInterval(() => {
      this.pulseService.loadOverview();
      this.secondsUntilRefresh.set(OVERVIEW_REFRESH_INTERVAL_S);
    }, OVERVIEW_REFRESH_INTERVAL_S * 1_000);

    this.destroyRef.onDestroy(() => {
      clearInterval(countdown);
      clearInterval(refresh);
    });
  }

  onSegmentHover(event: MouseEvent, segment: TimelineSegment): void {
    const { x, y } = computeViewportTooltipPosition(event, this.segTooltipEl()?.nativeElement, 160, 90);
    this.activeSegment.set({ segment, x, y });
  }

  onSegmentLeave(): void {
    this.activeSegment.set(null);
  }

  #buildCard(item: PulseOverviewGroupItem): OverviewCard {
    const latest = item.items[0];
    const state = latest?.state ?? PulseStates.Unknown;
    const isHealthy = state === PulseStates.Healthy;

    return {
      id: item.id,
      name: item.name,
      state,
      stateLabel: STATE_LABELS[state],
      message: latest?.message,
      to: latest?.to,
      isHealthy,
      borderColor: STATE_BORDER_VARS[state],
      cardBackground: isHealthy ? 'transparent' : `color-mix(in srgb, ${STATE_BORDER_VARS[state]} 6%, transparent)`,
      incidentCount: item.items.filter(
        (i) => i.state === PulseStates.Unhealthy || i.state === PulseStates.TimedOut,
      ).length,
      degradedCount: item.items.filter((i) => i.state === PulseStates.Degraded).length,
      uptimePercent: computeUptime(item.items),
      timelineSegments: this.#buildTimeline(item),
    };
  }

  #buildTimeline(item: PulseOverviewGroupItem): TimelineSegment[] {
    if (!item.items || item.items.length === 0) return [];

    const firstItem = item.items[0];
    const latest = firstItem.to ? new Date(firstItem.to).getTime() : null;
    if (!latest) return [];

    const cutoff = latest - TWELVE_HOURS_MS;
    const totalSpan = latest - cutoff; // fixed 12-hour window

    // Reverse so oldest is first (left → right chronological order),
    // drop segments entirely before the cutoff, clip the first crossing segment.
    // Widths are purely proportional to real duration; contiguous window-clipped
    // segments sum to <= 100% by construction, and a 1px CSS min-width (see
    // .timeline-segment) keeps brief changes visible without inflating them.
    const segments = [...item.items]
      .reverse()
      .filter((m) => m.from && m.to && new Date(m.to!).getTime() > cutoff)
      .map((m) => {
        const clippedFrom = Math.max(new Date(m.from!).getTime(), cutoff);
        const actualFrom = new Date(m.from!).getTime();
        const to = new Date(m.to!).getTime();
        const visibleMs = to - clippedFrom;
        const fullMs = to - actualFrom;
        return {
          widthPercent: (visibleMs / totalSpan) * 100,
          color: STATE_BORDER_VARS[m.state],
          state: m.state,
          duration: formatDuration(fullMs),
          start: this.#formatDate(actualFrom),
          end: this.#formatDate(to),
        };
      });

    return segments;
  }

  #formatDate(timestamp: number): string {
    const d = new Date(timestamp);
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    const h = String(d.getHours()).padStart(2, '0');
    const m = String(d.getMinutes()).padStart(2, '0');
    return `${d.getDate()} ${months[d.getMonth()]} ${h}:${m}`;
  }
}
