import { Component, ChangeDetectionStrategy, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { DecimalPipe } from '@angular/common';
import { NgbTooltip } from '@ng-bootstrap/ng-bootstrap';
import { PulseStates } from '../../../models/pulse-states.enum';
import { StatusBadgeComponent } from '../../../components/status-badge/status-badge.component';
import { TimeAgoPipe } from '../../../pipes/time-ago.pipe';

export interface TimelineSegment {
  widthPercent: number;
  color: string;
  state: PulseStates;
  duration: string;
  start: string;
  end: string;
}

export interface OverviewCard {
  id: string;
  name: string;
  state: PulseStates;
  stateLabel: string;
  message: string | undefined;
  to: string | undefined;
  isHealthy: boolean;
  borderColor: string;
  cardBackground: string;
  incidentCount: number;
  degradedCount: number;
  uptimePercent: number;
  timelineSegments: TimelineSegment[];
}

@Component({
  selector: 'app-overview-card',
  imports: [RouterLink, DecimalPipe, NgbTooltip, StatusBadgeComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './overview-card.component.html',
  styleUrl: './overview-card.component.css',
})
export class OverviewCardComponent {
  readonly card = input.required<OverviewCard>();
  readonly compact = input(false);

  readonly segmentHover = output<{ event: MouseEvent; segment: TimelineSegment }>();
  readonly segmentLeave = output<void>();
}
