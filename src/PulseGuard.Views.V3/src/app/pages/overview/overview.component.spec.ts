import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { By } from '@angular/platform-browser';
import { signal } from '@angular/core';
import { vi } from 'vitest';
import { OverviewComponent } from './overview.component';
import { PulseService } from '../../services/pulse.service';
import { PulseOverviewGroup, PulseOverviewGroupItem, PulseOverviewItem } from '../../models/pulse-overview.model';
import { PulseStates } from '../../models/pulse-states.enum';
import { OverviewCardComponent } from './overview-card/overview-card.component';

describe('OverviewComponent', () => {
  let fixture: ComponentFixture<OverviewComponent>;
  let component: OverviewComponent;
  let overview: ReturnType<typeof signal<PulseOverviewGroup[]>>;
  let pulseService: { overview: typeof overview; loading: ReturnType<typeof signal<boolean>>; loadOverview: ReturnType<typeof vi.fn> };

  const NOW = new Date('2026-06-01T12:00:00Z').getTime();
  const MIN = 60_000;

  function entry(state: PulseStates, fromMinAgo: number, toMinAgo: number): PulseOverviewItem {
    return {
      state,
      message: `${state} message`,
      from: new Date(NOW - fromMinAgo * MIN).toISOString(),
      to: new Date(NOW - toMinAgo * MIN).toISOString(),
    };
  }

  /** Items are newest-first; the first entry drives the card's current state. */
  function service(id: string, name: string, items: PulseOverviewItem[]): PulseOverviewGroupItem {
    return { id, name, items };
  }

  function cardElements(): HTMLElement[] {
    return Array.from(fixture.nativeElement.querySelectorAll('app-overview-card'));
  }

  function cardNames(): string[] {
    return cardElements().map((el) => el.querySelector('.card-title')?.textContent?.trim() ?? '');
  }

  function clickFilter(index: number): void {
    const buttons = fixture.nativeElement.querySelectorAll('.btn-group button') as NodeListOf<HTMLButtonElement>;
    buttons[index].click();
    fixture.detectChanges();
  }

  function clickButtonByTitle(title: string): void {
    const button = fixture.nativeElement.querySelector(`button[title="${title}"]`) as HTMLButtonElement;
    button.click();
    fixture.detectChanges();
  }

  function setOverview(groups: PulseOverviewGroup[]): void {
    overview.set(groups);
    fixture.detectChanges();
  }

  const healthy = service('healthy', 'Healthy App', [entry(PulseStates.Healthy, 10, 0)]);
  const incidentNow = service('incident-now', 'Down Now', [entry(PulseStates.Unhealthy, 5, 0)]);
  const historyIncident = service('history-incident', 'Past Incident', [
    entry(PulseStates.Healthy, 30, 0),
    entry(PulseStates.TimedOut, 60, 30),
  ]);
  const degradedNow = service('degraded-now', 'Slow Now', [entry(PulseStates.Degraded, 5, 0)]);
  const historyDegraded = service('history-degraded', 'Slow Earlier', [
    entry(PulseStates.Healthy, 30, 0),
    entry(PulseStates.Degraded, 60, 30),
  ]);

  const groups: PulseOverviewGroup[] = [
    { group: 'Prod', items: [healthy, incidentNow, historyIncident] },
    { group: '', items: [degradedNow, historyDegraded] },
  ];

  beforeEach(async () => {
    vi.spyOn(Date, 'now').mockReturnValue(NOW);
    overview = signal<PulseOverviewGroup[]>(groups);
    pulseService = {
      overview,
      loading: signal(false),
      loadOverview: vi.fn(),
    };

    await TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: PulseService, useValue: pulseService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OverviewComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
    vi.restoreAllMocks();
  });

  describe('grouping', () => {
    it('should load the overview on init', () => {
      expect(pulseService.loadOverview).toHaveBeenCalled();
    });

    it('should render one section per group with the ungrouped section labelled', () => {
      const headers = Array.from(fixture.nativeElement.querySelectorAll('section h5'), (h) => (h as HTMLElement).textContent?.trim());

      expect(headers).toEqual(['Prod', 'Ungrouped']);
      expect(component.sections().map((s) => s.group)).toEqual(['Prod', '']);
    });

    it('should render every card in the unfiltered view', () => {
      expect(cardNames()).toEqual(['Healthy App', 'Down Now', 'Past Incident', 'Slow Now', 'Slow Earlier']);
    });

    it('should derive card state, incident and degraded counts from the timeline', () => {
      const past = component.sections()[0].cards.find((c) => c.id === 'history-incident');

      expect(past?.state).toBe(PulseStates.Healthy);
      expect(past?.incidentCount).toBe(1);
      expect(past?.degradedCount).toBe(0);
    });

    it('should show the loading spinner before any overview data arrives', () => {
      pulseService.loading.set(true);
      overview.set([]);
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelector('app-loading-spinner')).not.toBeNull();
      expect(fixture.nativeElement.querySelector('app-overview-card')).toBeNull();
    });
  });

  describe('filtering', () => {
    it('should show all cards for the "all" filter', () => {
      clickFilter(0);
      expect(component.filterMode()).toBe('all');
      expect(cardNames()).toHaveLength(5);
    });

    it('should show cards with incidents in history for the "incidents" filter', () => {
      clickFilter(1);

      expect(component.filterMode()).toBe('incidents');
      expect(cardNames()).toEqual(['Down Now', 'Past Incident']);
    });

    it('should show cards with incidents or degradation in history for the "issues" filter', () => {
      clickFilter(2);

      expect(component.filterMode()).toBe('issues');
      expect(cardNames()).toEqual(['Down Now', 'Past Incident', 'Slow Now', 'Slow Earlier']);
    });

    it('should filter on current state when history filtering is turned off', () => {
      clickFilter(1);
      clickButtonByTitle('Filtering on full history');

      expect(component.filterHistory()).toBe(false);
      expect(cardNames()).toEqual(['Down Now']);

      clickFilter(2);
      expect(cardNames()).toEqual(['Down Now', 'Slow Now']);
    });

    it('should hide the history toggle in the "all" view', () => {
      expect(fixture.nativeElement.querySelector('button[title="Filtering on full history"]')).toBeNull();

      clickFilter(1);
      expect(fixture.nativeElement.querySelector('button[title="Filtering on full history"]')).not.toBeNull();
    });

    it('should show an empty message when nothing matches the filter', () => {
      setOverview([{ group: 'Prod', items: [healthy] }]);
      clickFilter(1);

      expect(cardElements()).toHaveLength(0);
      expect(fixture.nativeElement.textContent).toContain('No incident services right now.');
    });
  });

  describe('compact mode', () => {
    it('should toggle the compact layout for cards', () => {
      expect(component.compact()).toBe(false);
      expect(fixture.nativeElement.querySelector('app-overview-card .overview-card.compact')).toBeNull();

      clickButtonByTitle('Toggle compact view');

      expect(component.compact()).toBe(true);
      expect(fixture.nativeElement.querySelector('app-overview-card .overview-card.compact')).not.toBeNull();
      const compactButton = fixture.nativeElement.querySelector('button[title="Toggle compact view"]') as HTMLButtonElement;
      expect(compactButton.getAttribute('aria-pressed')).toBe('true');
      expect(compactButton.textContent).toContain('Normal');

      clickButtonByTitle('Toggle compact view');
      expect(component.compact()).toBe(false);
    });
  });

  describe('card rendering', () => {
    it('should render each card through OverviewCardComponent with its state label and message', () => {
      const cards = fixture.debugElement.queryAll(By.directive(OverviewCardComponent));
      expect(cards).toHaveLength(5);

      const downNow = cards.find((c) => (c.componentInstance as OverviewCardComponent).card().id === 'incident-now');
      expect(downNow).toBeDefined();
      const text = (downNow?.nativeElement as HTMLElement).textContent ?? '';
      expect(text).toContain('Down Now');
      expect(text).toContain('Unhealthy message');
    });
  });

  describe('timeline tooltip', () => {
    beforeEach(() => {
      const card = cardElements().find((el) => el.textContent?.includes('Past Incident'));
      expect(card).toBeDefined();
    });

    function segmentEl(): HTMLElement {
      const card = cardElements().find((el) => el.textContent?.includes('Past Incident'));
      return card?.querySelector('.timeline-segment') as HTMLElement;
    }

    it('should show the segment tooltip on hover and hide it on leave', () => {
      const segment = segmentEl();
      expect(segment).not.toBeNull();

      segment.dispatchEvent(new MouseEvent('mousemove', { bubbles: true, clientX: 100, clientY: 100 }));
      fixture.detectChanges();

      const active = component.activeSegment();
      expect(active).not.toBeNull();
      expect(active?.segment.state).toBe(PulseStates.TimedOut);
      expect(active?.segment.duration).toBeTruthy();

      const tooltip = fixture.nativeElement.querySelector('.seg-tooltip') as HTMLElement;
      expect(tooltip).not.toBeNull();
      expect(tooltip.textContent).toContain(active?.segment.start);
      expect(tooltip.textContent).toContain(active?.segment.end);

      const bar = segment.closest('.timeline-bar') as HTMLElement;
      bar.dispatchEvent(new MouseEvent('mouseleave'));
      fixture.detectChanges();

      expect(component.activeSegment()).toBeNull();
      expect(fixture.nativeElement.querySelector('.seg-tooltip')).toBeNull();
    });

    it('should position the tooltip relative to the pointer', () => {
      segmentEl().dispatchEvent(new MouseEvent('mousemove', { bubbles: true, clientX: 200, clientY: 300 }));
      fixture.detectChanges();

      const active = component.activeSegment();
      expect(active?.x).toBeGreaterThan(200);
      expect(active?.y).toBeLessThan(300);
    });
  });
});
