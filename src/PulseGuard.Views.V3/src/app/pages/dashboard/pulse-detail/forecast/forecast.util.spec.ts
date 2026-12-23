import {
  calculateStateProbabilities,
  calculateAIC,
  selectOptimalLag,
  fitAndForecast,
  enhanceWithVolatility,
  buildForecastSeries,
  buildForecastStats,
  standardDeviation,
  randomNormal,
  HourlyProb,
} from './forecast.util';
import { PulseStates } from '../../../../models/pulse-states.enum';

describe('forecast.util', () => {
  describe('standardDeviation', () => {
    it('returns 0 for empty and constant arrays', () => {
      expect(standardDeviation([])).toBe(0);
      expect(standardDeviation([42, 42, 42])).toBe(0);
    });

    it('computes population standard deviation accurately', () => {
      expect(standardDeviation([2, 4, 4, 4, 5, 5, 7, 9])).toBeCloseTo(2, 6);
    });
  });

  describe('randomNormal', () => {
    it('returns finite numbers using Box-Muller transform', () => {
      expect(Number.isFinite(randomNormal())).toBe(true);
      // With u1 = 1 - 0.5 = 0.5, u2 = 1 - 0.25 = 0.75 => sin(1.5 * pi) = -1
      const seq = [0.5, 0.25];
      let idx = 0;
      const val = randomNormal(() => seq[idx++]);
      expect(val).toBeCloseTo(-Math.sqrt(-2 * Math.log(0.5)), 6);
    });
  });

  describe('calculateStateProbabilities', () => {
    it('returns empty array for empty input', () => {
      expect(calculateStateProbabilities([])).toEqual([]);
    });

    it('groups records into sorted hourly buckets with percentages summing to 100', () => {
      const h1 = new Date(2026, 0, 1, 10, 15).getTime();
      const h1b = new Date(2026, 0, 1, 10, 45).getTime();
      const h0 = new Date(2026, 0, 1, 9, 5).getTime();

      const probs = calculateStateProbabilities([
        { timestamp: h1, state: PulseStates.Healthy },
        { timestamp: h1b, state: PulseStates.Degraded },
        { timestamp: h0, state: PulseStates.Healthy },
      ]);

      expect(probs).toHaveLength(2);
      expect(probs[0].timestamp).toBe(new Date(2026, 0, 1, 9, 0).getTime());
      expect(probs[0].states[PulseStates.Healthy]).toBe(100);

      expect(probs[1].timestamp).toBe(new Date(2026, 0, 1, 10, 0).getTime());
      expect(probs[1].states[PulseStates.Healthy]).toBe(50);
      expect(probs[1].states[PulseStates.Degraded]).toBe(50);
    });
  });

  describe('calculateAIC and selectOptimalLag', () => {
    it('returns Infinity / lag 1 for empty or short series', () => {
      expect(calculateAIC([], 1)).toBe(Infinity);
      expect(calculateAIC([[100]], 1)).toBe(Infinity);
      expect(selectOptimalLag([], 12)).toBe(1);
      expect(selectOptimalLag([[100, 0], [100, 0]], 12)).toBe(1);
    });

    it('prefers lag 1 on a constant series and stays within bounds', () => {
      const matrix = Array.from({ length: 60 }, () => [80, 20]);
      const lag = selectOptimalLag(matrix, 24);
      expect(lag).toBe(1);
      expect(lag).toBeLessThanOrEqual(Math.floor(matrix.length / 10));
    });

    it('returns a valid lag within [1, min(maxLags, floor(n/10))] for varying data', () => {
      const matrix = Array.from({ length: 100 }, (_, i) => {
        const h = 50 + 30 * Math.sin((i / 6) * Math.PI);
        return [h, 100 - h];
      });
      const lag = selectOptimalLag(matrix, 5);
      expect(lag).toBeGreaterThanOrEqual(1);
      expect(lag).toBeLessThanOrEqual(5);
    });
  });

  describe('fitAndForecast', () => {
    it('returns empty array for empty input or non-positive periods', () => {
      expect(fitAndForecast([], 2, 10)).toEqual([]);
      expect(fitAndForecast([[100, 0]], 1, 0)).toEqual([]);
      expect(fitAndForecast([[100, 0]], 1, -5)).toEqual([]);
    });

    it('produces normalized rows within [0, 100] matching requested periods and state count', () => {
      const data = [
        [90, 10, 0],
        [80, 15, 5],
        [70, 20, 10],
        [85, 10, 5],
      ];
      const result = fitAndForecast(data, 2, 24);

      expect(result).toHaveLength(24);
      for (const row of result) {
        expect(row).toHaveLength(3);
        let sum = 0;
        for (const v of row) {
          expect(v).toBeGreaterThanOrEqual(0);
          expect(v).toBeLessThanOrEqual(100);
          sum += v;
        }
        expect(sum).toBeCloseTo(100, 6);
      }
    });

    it('handles lagOrder greater than history length without NaN', () => {
      const result = fitAndForecast([[60, 40]], 10, 3);
      expect(result).toHaveLength(3);
      expect(result[0][0]).toBeCloseTo(60, 6);
      expect(result[0][1]).toBeCloseTo(40, 6);
    });
  });

  describe('enhanceWithVolatility', () => {
    const baseTime = new Date(2026, 0, 1, 0, 0).getTime();
    const hourMs = 3_600_000;
    const states = [PulseStates.Healthy, PulseStates.Degraded];

    function buildDiurnalHistory(hours: number): HourlyProb[] {
      return Array.from({ length: hours }, (_, i) => {
        const ts = baseTime + i * hourMs;
        const hour = new Date(ts).getHours();
        // Strong diurnal pattern: hour 0-11 is 90% Healthy, hour 12-23 is 50% Healthy
        const healthy = hour < 12 ? 90 : 50;
        return {
          timestamp: ts,
          states: { [PulseStates.Healthy]: healthy, [PulseStates.Degraded]: 100 - healthy },
        };
      });
    }

    it('returns empty array for empty forecast or states', () => {
      expect(enhanceWithVolatility([], [], states, 1, 0.5)).toEqual([]);
      expect(enhanceWithVolatility([[50, 50]], [], [], 1, 0.5)).toEqual([]);
    });

    it('preserves baseline forecast when volatilityScale and patternStrength are 0', () => {
      const hist = buildDiurnalHistory(48);
      const base = [[70, 30], [70, 30], [70, 30]];
      const result = enhanceWithVolatility(base, hist, states, 0, 0, () => 1);
      expect(result).toEqual(base);
    });

    it('applies volatility noise scaled by volatilityScale and keeps values in [0, 100]', () => {
      const hist = buildDiurnalHistory(48);
      const base = Array.from({ length: 12 }, () => [70, 30]);
      const noNoise = enhanceWithVolatility(base, hist, states, 0, 0, () => 1);
      const withNoise = enhanceWithVolatility(base, hist, states, 1.5, 0, () => 1);

      expect(withNoise[0][0]).toBeGreaterThan(noNoise[0][0]);
      for (const row of withNoise) {
        for (const v of row) {
          expect(v).toBeGreaterThanOrEqual(0);
          expect(v).toBeLessThanOrEqual(100);
        }
      }
    });

    it('applies diurnal pattern adjustment proportional to patternStrength', () => {
      // 48 hours ending at hour 23 => first forecast step is hour 0 (historically 90% Healthy vs 70% mean => +20 dev)
      const hist = buildDiurnalHistory(48);
      const base = Array.from({ length: 24 }, () => [70, 30]);

      const zeroPattern = enhanceWithVolatility(base, hist, states, 0, 0, () => 0);
      const halfPattern = enhanceWithVolatility(base, hist, states, 0, 0.5, () => 0);
      const fullPattern = enhanceWithVolatility(base, hist, states, 0, 1.0, () => 0);

      // Hour 0 (i=0) should shift Healthy upward as patternStrength increases
      expect(zeroPattern[0][0]).toBeCloseTo(70, 6);
      expect(halfPattern[0][0]).toBeGreaterThan(zeroPattern[0][0]);
      expect(fullPattern[0][0]).toBeGreaterThan(halfPattern[0][0]);

      // Hour 12 (i=12) should shift Healthy downward (50% vs 70% mean => -20 dev)
      expect(fullPattern[12][0]).toBeLessThan(zeroPattern[12][0]);
    });
  });

  describe('buildForecastSeries and buildForecastStats', () => {
    it('builds combined series with hourly forecast timestamps and computes stats', () => {
      const t0 = new Date(2026, 0, 1, 0, 0).getTime();
      const t1 = t0 + 3_600_000;
      const hist: HourlyProb[] = [
        { timestamp: t0, states: { Healthy: 80, Degraded: 20 } },
        { timestamp: t1, states: { Healthy: 60, Degraded: 40 } },
      ];
      const forecast = [
        [75, 25],
        [65, 35],
      ];
      const states = ['Healthy', 'Degraded'];

      const series = buildForecastSeries(hist, forecast, states, t1);
      expect(series).toHaveLength(2);
      expect(series[0].points).toHaveLength(4);
      expect(series[0].points[2]).toEqual({ x: t1 + 3_600_000, y: 75 });
      expect(series[0].points[3]).toEqual({ x: t1 + 2 * 3_600_000, y: 65 });

      const stats = buildForecastStats(hist, forecast, states);
      expect(stats).toHaveLength(2);
      expect(stats[0]).toEqual({
        state: 'Healthy',
        histStd: '10.00',
        forecastStd: '5.00',
        change: '-50.0%',
      });
    });

    it('reports N/A change when historical standard deviation is 0', () => {
      const hist: HourlyProb[] = [
        { timestamp: 0, states: { Healthy: 100 } },
        { timestamp: 3_600_000, states: { Healthy: 100 } },
      ];
      const stats = buildForecastStats(hist, [[100], [100]], ['Healthy']);
      expect(stats[0].change).toBe('N/A');
    });
  });
});
