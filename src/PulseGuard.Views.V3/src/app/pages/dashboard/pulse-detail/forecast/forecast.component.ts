import {
  Component, ChangeDetectionStrategy, input, output, signal,
  viewChild, ElementRef, effect,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import * as d3 from 'd3';
import { PulseCheckResultDetail } from '../../../../models/pulse-detail.model';
import { setupBrushAndZoom } from '../chart-rendering';
import { createChartRenderScheduler } from '../chart-lifecycle';
import {
  ForecastParams,
  ForecastSeries,
  ForecastStat,
  calculateStateProbabilities,
  selectOptimalLag,
  fitAndForecast,
  enhanceWithVolatility,
  buildForecastSeries,
  buildForecastStats,
} from './forecast.util';

@Component({
  selector: 'app-forecast',
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './forecast.component.html',
  styleUrl: './forecast.component.css',
})
export class ForecastComponent {
  readonly items = input.required<PulseCheckResultDetail[]>();
  readonly archivedLoading = input(false);
  readonly closed = output<void>();

  readonly params = signal<ForecastParams>({
    historicalDays: 30,
    forecastPeriods: 7,
    maxLags: 24,
    volatilityScale: 1.0,
    patternStrength: 0.5,
  });

  private readonly chartRef = viewChild<ElementRef<SVGSVGElement>>('forecastChart');
  private readonly scheduler = createChartRenderScheduler(() => this.renderChart());

  readonly generating = signal(false);
  readonly error = signal<string | null>(null);
  readonly logMessages = signal<string[]>([]);
  readonly showResults = signal(false);
  readonly chartSeries = signal<ForecastSeries[]>([]);
  readonly forecastStats = signal<ForecastStat[]>([]);

  constructor() {
    effect(() => {
      const svgEl = this.chartRef()?.nativeElement;
      this.scheduler.observeResize(svgEl?.parentElement);
      if (this.showResults() && svgEl) {
        this.chartSeries();
        this.scheduler.schedule();
      }
    });
  }

  private renderChart(): void {
    const svgEl = this.chartRef()?.nativeElement;
    if (!svgEl) return;
    const series = this.chartSeries();
    if (!series.length) return;

    const container = svgEl.parentElement!;
    const totalWidth = container.clientWidth || 600;
    const totalHeight = 400;
    const margin = { top: 10, right: 20, bottom: 30, left: 45 };
    const width = totalWidth - margin.left - margin.right;
    const height = totalHeight - margin.top - margin.bottom;

    const svg = d3.select(svgEl);
    svg.attr('width', totalWidth).attr('height', totalHeight);
    svg.selectAll('*').remove();

    const formatDay = d3.timeFormat('%b %d');
    const g = svg.append('g').attr('transform', `translate(${margin.left},${margin.top})`);

    const allPoints = series.flatMap((s) => s.points);
    const xExtent = d3.extent(allPoints, (p) => p.x) as [number, number];
    const xScale = d3.scaleTime().domain(xExtent).range([0, width]);
    const yScale = d3.scaleLinear().domain([0, 100]).range([height, 0]);

    svg.append('defs').append('clipPath').attr('id', 'forecast-clip')
      .append('rect').attr('width', width).attr('height', height);

    const xAxisG = g.append('g').attr('transform', `translate(0,${height})`)
      .call(d3.axisBottom(xScale).ticks(8).tickFormat((d) => formatDay(d as Date)));
    g.append('g')
      .call(d3.axisLeft(yScale).ticks(5).tickFormat((v) => `${v}%`));

    g.append('text')
      .attr('transform', 'rotate(-90)')
      .attr('y', -38).attr('x', -height / 2)
      .attr('text-anchor', 'middle').attr('font-size', '10px')
      .text('%');

    const plotG = g.append('g').attr('clip-path', 'url(#forecast-clip)');

    const drawLines = (xSc: d3.ScaleTime<number, number>) => {
      const lg = d3.line<{ x: number; y: number }>()
        .x((p) => xSc(p.x)).y((p) => yScale(p.y))
        .curve(d3.curveCatmullRom.alpha(0.1));
      plotG.selectAll('path').remove();
      for (const s of series) {
        plotG.append('path').datum(s.points)
          .attr('fill', 'none').attr('stroke', s.color).attr('stroke-width', 1.5).attr('d', lg);
      }
    };

    drawLines(xScale);

    setupBrushAndZoom({
      svg,
      brushParent: plotG,
      xScale,
      width,
      height,
      onRedraw: (xSc) => {
        xAxisG.call(d3.axisBottom(xSc).ticks(8).tickFormat((d) => formatDay(d as Date)));
        drawLines(xSc);
      },
    });
  }

  onClose(): void {
    this.closed.emit();
  }

  updateParam(key: keyof ForecastParams, value: number): void {
    this.params.update((p) => ({ ...p, [key]: value }));
  }

  async generate(): Promise<void> {
    this.generating.set(true);
    this.error.set(null);
    this.logMessages.set([]);
    this.showResults.set(false);

    try {
      const data = this.items();
      const p = this.params();

      this.log('Starting forecast generation...');

      const records = data
        .map((item) => ({ timestamp: item.timestamp, state: item.state }))
        .filter((r) => !isNaN(r.timestamp) && r.timestamp > 0);

      this.log(`Processed ${records.length} valid records`);
      if (records.length === 0) throw new Error('No valid data records found');

      const maxTime = records.reduce((max, r) => r.timestamp > max ? r.timestamp : max, records[0].timestamp);
      const cutoff = maxTime - p.historicalDays * 24 * 60 * 60 * 1000;
      const recent = records.filter((r) => r.timestamp >= cutoff);

      this.log(`Using last ${p.historicalDays} days: ${recent.length} records`);

      const stateProbs = calculateStateProbabilities(recent);
      this.log(`Calculated ${stateProbs.length} hourly probabilities`);

      if (stateProbs.length < 48) throw new Error(`Need at least 48 hours of data, have ${stateProbs.length}`);

      const statesSet = new Set<string>();
      for (const sp of stateProbs) {
        for (const s of Object.keys(sp.states)) statesSet.add(s);
      }
      const states = Array.from(statesSet).sort();

      const dataMatrix = stateProbs.map((sp) => states.map((s) => sp.states[s] || 0));

      const optimalLag = selectOptimalLag(dataMatrix, p.maxLags);
      this.log(`Optimal lag: ${optimalLag}`);

      const forecast = fitAndForecast(dataMatrix, optimalLag, p.forecastPeriods * 24);
      const enhanced = enhanceWithVolatility(forecast, stateProbs, states, p.volatilityScale, p.patternStrength);

      const lastTimestamp = stateProbs[stateProbs.length - 1].timestamp;
      this.chartSeries.set(buildForecastSeries(stateProbs, enhanced, states, lastTimestamp));
      this.forecastStats.set(buildForecastStats(stateProbs, enhanced, states));

      this.showResults.set(true);
      this.log('Forecast complete!');
    } catch (e: unknown) {
      this.error.set(e instanceof Error ? e.message : 'Unknown error');
    } finally {
      this.generating.set(false);
    }
  }

  private log(msg: string): void {
    this.logMessages.update((msgs) => [...msgs, `[${new Date().toLocaleTimeString()}] ${msg}`]);
  }
}
