import { Component, input, output } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject, Observable, Subject, of, throwError } from 'rxjs';
import { MockInstance, vi } from 'vitest';
import { PulseDetailComponent } from './pulse-detail.component';
import { PulseDetailService } from '../../../services/pulse-detail.service';
import { PulseCheckResultDetail, PulseDetailResultGroup, PulseMetricsResultGroup } from '../../../models/pulse-detail.model';
import { PulseHeatmaps } from '../../../models/pulse-heatmap.model';
import { PulseStates } from '../../../models/pulse-states.enum';
import { ResponseChartComponent } from './response-chart/response-chart.component';
import { MetricsChartComponent } from './metrics-chart/metrics-chart.component';
import { HeatmapComponent } from './heatmap/heatmap.component';
import { HealthBarComponent } from '../../../components/health-bar/health-bar.component';
import { DateRangeSelectorComponent } from '../../../components/date-range-selector/date-range-selector.component';
import { DEFAULT_DECIMATION, DEFAULT_PERCENTILE } from '../../../constants';

@Component({ selector: 'app-response-chart', template: '' })
class ResponseChartStubComponent {
  readonly items = input<unknown>();
  readonly decimation = input<unknown>();
  readonly percentile = input<unknown>();
  readonly deployments = input<unknown>();
  readonly overlays = input<unknown>();
}

@Component({ selector: 'app-metrics-chart', template: '' })
class MetricsChartStubComponent {
  readonly metrics = input<unknown>();
  readonly decimation = input<unknown>();
  readonly percentile = input<unknown>();
  readonly dateRange = input<unknown>();
}

@Component({ selector: 'app-heatmap', template: '' })
class HeatmapStubComponent {
  readonly data = input<unknown>();
  readonly deployments = input<unknown>();
  readonly dayClicked = output<string>();
}

@Component({ selector: 'app-health-bar', template: '' })
class HealthBarStubComponent {
  readonly detailItems = input<unknown>();
  readonly tiny = input<unknown>();
}

@Component({ selector: 'app-date-range-selector', template: '' })
class DateRangeSelectorStubComponent {
  readonly setRange = input<unknown>();
  readonly rangeChange = output<unknown>();
}

describe('PulseDetailComponent', () => {
  let fixture: ComponentFixture<PulseDetailComponent>;
  let component: PulseDetailComponent;
  let router: Router;
  let navigateSpy: MockInstance<Router['navigateByUrl']>;
  let detailService: {
    getDetails: ReturnType<typeof vi.fn>;
    getMetrics: ReturnType<typeof vi.fn>;
    getHeatmap: ReturnType<typeof vi.fn>;
    getDeployments: ReturnType<typeof vi.fn>;
    getArchivedDetails: ReturnType<typeof vi.fn>;
    getArchivedMetrics: ReturnType<typeof vi.fn>;
  };
  let queryParams: Record<string, string>;
  let queryParams$: BehaviorSubject<ReturnType<typeof convertToParamMap>>;

  const NOW = Date.now();

  function check(state: PulseStates, timestamp: number, elapsedMilliseconds?: number): PulseCheckResultDetail {
    return { state, timestamp, elapsedMilliseconds };
  }

  function detailGroup(id: string, items: PulseCheckResultDetail[]): PulseDetailResultGroup {
    return { group: 'Prod', name: `Name-${id}`, items };
  }

  const emptyMetrics: PulseMetricsResultGroup = { items: [] };
  const emptyHeatmaps: PulseHeatmaps = { id: 'x', items: [] };

  function obs<T>(value: T): Observable<T> {
    return of(value);
  }

  function setPulseId(id: string): void {
    fixture.componentRef.setInput('pulseId', id);
    fixture.detectChanges();
  }

  function createComponent(pulseId: string): void {
    fixture = TestBed.createComponent(PulseDetailComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('pulseId', pulseId);
    fixture.detectChanges();
  }

  beforeEach(async () => {
    queryParams = {};
    queryParams$ = new BehaviorSubject(convertToParamMap(queryParams));
    detailService = {
      getDetails: vi.fn(),
      getMetrics: vi.fn().mockReturnValue(obs(emptyMetrics)),
      getHeatmap: vi.fn().mockReturnValue(obs(emptyHeatmaps)),
      getDeployments: vi.fn().mockReturnValue(obs({ id: '', items: [] })),
      getArchivedDetails: vi.fn().mockReturnValue(obs(detailGroup('archived', []))),
      getArchivedMetrics: vi.fn().mockReturnValue(obs(emptyMetrics)),
    };

    await TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: PulseDetailService, useValue: detailService },
        {
          provide: ActivatedRoute,
          useFactory: () => ({
            snapshot: { queryParamMap: convertToParamMap(queryParams) },
            queryParamMap: queryParams$.asObservable(),
          }),
        },
      ],
    })
      .overrideComponent(PulseDetailComponent, {
        remove: { imports: [ResponseChartComponent, MetricsChartComponent, HeatmapComponent, HealthBarComponent, DateRangeSelectorComponent] },
        add: { imports: [ResponseChartStubComponent, MetricsChartStubComponent, HeatmapStubComponent, HealthBarStubComponent, DateRangeSelectorStubComponent] },
      })
      .compileComponents();

    router = TestBed.inject(Router);
    navigateSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
  });

  afterEach(() => {
    fixture?.destroy();
  });

  describe('initial load', () => {
    it('should fetch every resource for the pulse and render the header', () => {
      detailService.getDetails.mockReturnValue(obs(detailGroup('p1', [check(PulseStates.Healthy, NOW - 1000, 120)])));

      createComponent('p1');

      expect(detailService.getDetails).toHaveBeenCalledWith('p1');
      expect(detailService.getMetrics).toHaveBeenCalledWith('p1');
      expect(detailService.getHeatmap).toHaveBeenCalledWith('p1');
      expect(detailService.getDeployments).toHaveBeenCalledWith('p1');
      expect(component.loading()).toBe(false);
      expect(component.headerText()).toBe('Prod > Name-p1');
      expect(fixture.nativeElement.textContent).toContain('Prod > Name-p1');
    });

    it('should show the spinner while loading and drop stale data when the pulse changes', () => {
      const pending = new Subject<PulseDetailResultGroup>();
      detailService.getDetails.mockReturnValueOnce(pending.asObservable());

      createComponent('p1');

      expect(component.loading()).toBe(true);
      expect(component.headerText()).toBe('...');
      expect(fixture.nativeElement.querySelector('app-loading-spinner')).not.toBeNull();
      expect(fixture.nativeElement.querySelector('app-health-bar')).toBeNull();

      detailService.getDetails.mockImplementation((id: string) =>
        obs(detailGroup(id, [check(PulseStates.Healthy, NOW - 1000)])),
      );
      setPulseId('p2');
      expect(component.detailData()?.name).toBe('Name-p2');

      pending.next(detailGroup('p1', [check(PulseStates.Unhealthy, NOW - 2000)]));
      pending.complete();

      expect(component.detailData()?.name).toBe('Name-p2');
    });

    it('should show an empty page when the detail request fails', () => {
      detailService.getDetails.mockReturnValue(throwError(() => new Error('down')));

      createComponent('p1');

      expect(component.detailData()).toBeNull();
      expect(component.loading()).toBe(false);
    });
  });

  describe('archived data race', () => {
    it('should discard archived data that arrives after the pulse id has switched', () => {
      detailService.getDetails.mockImplementation((id: string) =>
        obs(detailGroup(id, [check(PulseStates.Healthy, NOW - 1000)])),
      );
      const archivedP1 = new Subject<PulseDetailResultGroup>();
      detailService.getArchivedDetails.mockImplementation((id: string) =>
        id === 'p1' ? archivedP1.asObservable() : obs(detailGroup(id, [])),
      );
      createComponent('p1');

      component.onDateRangeChange({ from: new Date(0), to: new Date(NOW) });
      expect(component.archivedLoading()).toBe(true);

      setPulseId('p2');
      expect(component.archivedLoading()).toBe(false);

      archivedP1.next(detailGroup('p1', [check(PulseStates.Unhealthy, NOW - 5 * 3600_000)]));
      archivedP1.complete();

      expect(component.archivedMerged()).toBe(false);
      expect(component.detailData()?.items).toHaveLength(1);
      expect(component.detailData()?.items[0].state).toBe(PulseStates.Healthy);
    });

    it('should prepend archived items once the archived request for the current pulse completes', () => {
      detailService.getDetails.mockReturnValue(obs(detailGroup('p1', [check(PulseStates.Healthy, NOW - 1000)])));
      detailService.getArchivedDetails.mockReturnValue(
        obs(detailGroup('p1', [check(PulseStates.Degraded, NOW - 3 * 3600_000)])),
      );
      createComponent('p1');

      component.openForecast();

      expect(component.archivedMerged()).toBe(true);
      expect(component.archivedLoading()).toBe(false);
      expect(component.detailData()?.items.map((i) => i.state)).toEqual([
        PulseStates.Degraded,
        PulseStates.Healthy,
      ]);
    });
  });

  describe('stats', () => {
    it('should compute and render the summary statistics for the visible items', () => {
      detailService.getDetails.mockReturnValue(
        obs(detailGroup('p1', [
          check(PulseStates.Healthy, NOW - 3000, 100),
          check(PulseStates.Unhealthy, NOW - 2000, 300),
        ])),
      );

      createComponent('p1');
      fixture.detectChanges();

      const values = Object.fromEntries(component.stats().map((s) => [s.label, s.value]));
      expect(values['Average']).toBe('200 ms');
      expect(values['Slowest']).toBe('300 ms');
      expect(values['Uptime']).toBe('50.00%');
      expect(values['Error Rate']).toBe('50.00%');
      expect(values['Time-out Rate']).toBe('0.00%');
      expect(values['Volatility']).toBe('100.00%');
      expect(component.currentState()).toBe(PulseStates.Unhealthy);

      const rendered = Array.from(fixture.nativeElement.querySelectorAll('.card-text'), (el) => (el as HTMLElement).textContent?.trim());
      expect(rendered).toContain('200 ms');
      expect(rendered).toContain('50.00%');
    });

    it('should show placeholders when there are no items in range', () => {
      detailService.getDetails.mockReturnValue(obs(detailGroup('p1', [])));

      createComponent('p1');

      expect(component.stats().every((s) => s.value === '...')).toBe(true);
      expect(component.currentState()).toBe(PulseStates.Unknown);
    });
  });

  describe('decimation and percentile', () => {
    beforeEach(() => {
      detailService.getDetails.mockReturnValue(obs(detailGroup('p1', [check(PulseStates.Healthy, NOW - 1000, 50)])));
    });

    it('should read the initial values from the query string', () => {
      queryParams['decimation'] = '60';
      queryParams['percentile'] = '95';
      queryParams$.next(convertToParamMap(queryParams));

      createComponent('p1');

      expect(component.decimation()).toBe(60);
      expect(component.percentile()).toBe(95);
    });

    it('should default to the configured values when the query string is empty', () => {
      createComponent('p1');

      expect(component.decimation()).toBe(DEFAULT_DECIMATION);
      expect(component.percentile()).toBe(DEFAULT_PERCENTILE);
    });

    it('should update the decimation signal and the URL when changed', () => {
      createComponent('p1');

      component.onDecimationChange(60);

      expect(component.decimation()).toBe(60);
      const navigated = navigateSpy.mock.calls[0][0] as ReturnType<Router['parseUrl']>;
      expect(navigated.queryParams['decimation']).toBe('60');
    });

    it('should remove the percentile query param when reset to the default', () => {
      createComponent('p1');

      component.onPercentileChange(99);
      component.onPercentileChange(DEFAULT_PERCENTILE);

      expect(component.percentile()).toBe(DEFAULT_PERCENTILE);
      const navigated = navigateSpy.mock.calls[1][0] as ReturnType<Router['parseUrl']>;
      expect(navigated.queryParams['percentile']).toBeUndefined();
    });
  });
});
