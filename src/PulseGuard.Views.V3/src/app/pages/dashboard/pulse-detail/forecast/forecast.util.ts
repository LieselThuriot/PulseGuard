import { STATE_COLORS } from '../../../../models/pulse-states.enum';

export interface ForecastParams {
  historicalDays: number;
  forecastPeriods: number;
  maxLags: number;
  volatilityScale: number;
  patternStrength: number;
}

export interface ForecastRecord {
  timestamp: number;
  state: string;
}

export interface HourlyProb {
  timestamp: number;
  states: Record<string, number>;
}

export interface ForecastSeries {
  label: string;
  color: string;
  points: { x: number; y: number }[];
}

export interface ForecastStat {
  state: string;
  histStd: string;
  forecastStd: string;
  change: string;
}

const HOUR_MS = 3_600_000;

export function calculateStateProbabilities(records: readonly ForecastRecord[]): HourlyProb[] {
  const hourlyGroups = new Map<number, string[]>();

  for (const r of records) {
    const d = new Date(r.timestamp);
    const key = new Date(d.getFullYear(), d.getMonth(), d.getDate(), d.getHours()).getTime();
    const group = hourlyGroups.get(key) ?? [];
    group.push(r.state);
    hourlyGroups.set(key, group);
  }

  const result: HourlyProb[] = [];
  const sortedKeys = Array.from(hourlyGroups.keys()).sort((a, b) => a - b);

  for (const key of sortedKeys) {
    const states = hourlyGroups.get(key)!;
    const total = states.length;
    const counts: Record<string, number> = {};
    for (const s of states) counts[s] = (counts[s] ?? 0) + 1;
    const stateProb: Record<string, number> = {};
    for (const [s, c] of Object.entries(counts)) stateProb[s] = (c / total) * 100;
    result.push({ timestamp: key, states: stateProb });
  }

  return result;
}

export function calculateAIC(data: readonly (readonly number[])[], lagOrder: number): number {
  const T = data.length - lagOrder;
  const k = data[0]?.length ?? 0;
  if (T <= 0 || k === 0 || lagOrder < 1) return Infinity;

  const numParams = k * k * lagOrder + k;
  let rss = 0;

  for (let t = lagOrder; t < data.length; t++) {
    for (let i = 0; i < k; i++) {
      let pred = 0;
      for (let lag = 0; lag < lagOrder; lag++) {
        pred += data[t - 1 - lag][i];
      }
      pred /= lagOrder;
      rss += Math.pow(data[t][i] - pred, 2);
    }
  }

  return T * Math.log(Math.max(rss / T, 1e-12)) + 2 * numParams;
}

export function selectOptimalLag(dataMatrix: readonly (readonly number[])[], maxLags: number): number {
  const maxTest = Math.min(maxLags, Math.floor(dataMatrix.length / 10));
  if (maxTest < 1) return 1;

  let bestAIC = Infinity;
  let bestLag = 1;

  for (let lag = 1; lag <= maxTest; lag++) {
    const aic = calculateAIC(dataMatrix, lag);
    if (aic < bestAIC) {
      bestAIC = aic;
      bestLag = lag;
    }
  }
  return bestLag;
}

export function fitAndForecast(
  data: readonly (readonly number[])[],
  lagOrder: number,
  periods: number,
): number[][] {
  if (!data.length || periods <= 0) return [];
  const k = data[0]?.length ?? 0;
  if (k === 0) return [];

  const effectiveLag = Math.max(1, lagOrder);
  const forecast: number[][] = [];
  const history = data.map((row) => [...row]);

  for (let t = 0; t < periods; t++) {
    const pred = new Array<number>(k).fill(0);
    const availableLags = Math.min(effectiveLag, history.length);
    for (let lag = 0; lag < availableLags; lag++) {
      const idx = history.length - 1 - lag;
      for (let j = 0; j < k; j++) {
        pred[j] += history[idx][j] / availableLags;
      }
    }

    const clamped = pred.map((v) => Math.max(0, Math.min(100, v)));
    const sum = clamped.reduce((a, b) => a + b, 0);
    const normalized = sum > 0 ? clamped.map((v) => (v / sum) * 100) : clamped;

    forecast.push(normalized);
    history.push([...normalized]);
  }

  return forecast;
}

export function enhanceWithVolatility(
  forecast: readonly (readonly number[])[],
  historical: readonly HourlyProb[],
  states: readonly string[],
  volatilityScale: number,
  patternStrength: number,
  normalRng: () => number = randomNormal,
): number[][] {
  if (!forecast.length || !states.length) return [];

  const enhanced = forecast.map((row) => [...row]);
  const recent = historical.slice(-7 * 24);
  const clampedPattern = Math.max(0, Math.min(1, patternStrength));

  const volatilities = states.map((state) => {
    const vals = recent.map((sp) => sp.states[state] || 0);
    return standardDeviation(vals);
  });

  // Compute diurnal (hour-of-day) deviation from each state's recent mean
  const stateMeans = states.map((state) => {
    if (!recent.length) return 0;
    let sum = 0;
    for (const sp of recent) sum += sp.states[state] || 0;
    return sum / recent.length;
  });

  const hourlySums: number[][] = Array.from({ length: 24 }, () => new Array<number>(states.length).fill(0));
  const hourlyCounts = new Array<number>(24).fill(0);
  for (const sp of recent) {
    const hour = new Date(sp.timestamp).getHours();
    hourlyCounts[hour]++;
    for (let j = 0; j < states.length; j++) {
      hourlySums[hour][j] += sp.states[states[j]] || 0;
    }
  }

  const hourlyDeviations: number[][] = hourlySums.map((sums, hour) => {
    const count = hourlyCounts[hour];
    if (count === 0) return new Array<number>(states.length).fill(0);
    return sums.map((sum, j) => sum / count - stateMeans[j]);
  });

  const lastTimestamp = historical.length > 0 ? historical[historical.length - 1].timestamp : 0;
  const prevNoise = new Array<number>(states.length).fill(0);

  for (let i = 0; i < enhanced.length; i++) {
    const decay = Math.exp(-i / (enhanced.length * 1.5));
    const forecastHour = new Date(lastTimestamp + (i + 1) * HOUR_MS).getHours();

    for (let j = 0; j < states.length; j++) {
      const noise = i === 0
        ? normalRng() * volatilities[j] * volatilityScale * 0.15
        : 0.7 * prevNoise[j] + 0.3 * normalRng() * volatilities[j] * volatilityScale * 0.15;

      const patternAdj = clampedPattern * hourlyDeviations[forecastHour][j];

      enhanced[i][j] += (noise + patternAdj) * decay;
      enhanced[i][j] = Math.max(0, Math.min(100, enhanced[i][j]));
      prevNoise[j] = noise;
    }

    const sum = enhanced[i].reduce((a, b) => a + b, 0);
    if (sum > 0 && (sum > 120 || sum < 80)) {
      const factor = 100 / sum;
      enhanced[i] = enhanced[i].map((v) => Math.max(0, Math.min(100, v * factor)));
    }
  }

  return enhanced;
}

export function buildForecastSeries(
  historical: readonly HourlyProb[],
  forecast: readonly (readonly number[])[],
  states: readonly string[],
  lastTimestamp: number,
  stateColors: Record<string, string> = STATE_COLORS as Record<string, string>,
): ForecastSeries[] {
  return states.map((state, idx) => {
    const color = stateColors[state] ?? '#6c757d';
    const histPoints = historical.map((h) => ({ x: h.timestamp, y: h.states[state] || 0 }));
    const forePoints = forecast.map((f, i) => ({ x: lastTimestamp + (i + 1) * HOUR_MS, y: f[idx] }));
    return { label: state, color, points: [...histPoints, ...forePoints] };
  });
}

export function buildForecastStats(
  historical: readonly HourlyProb[],
  forecast: readonly (readonly number[])[],
  states: readonly string[],
): ForecastStat[] {
  return states.map((state, idx) => {
    const histVals = historical.map((h) => h.states[state] || 0);
    const foreVals = forecast.map((f) => f[idx]);
    const histStd = standardDeviation(histVals);
    const foreStd = standardDeviation(foreVals);
    const change = histStd > 0 ? `${(((foreStd - histStd) / histStd) * 100).toFixed(1)}%` : 'N/A';

    return {
      state,
      histStd: histStd.toFixed(2),
      forecastStd: foreStd.toFixed(2),
      change,
    };
  });
}

export function standardDeviation(values: readonly number[]): number {
  if (!values.length) return 0;
  const mean = values.reduce((a, b) => a + b, 0) / values.length;
  const variance = values.reduce((a, b) => a + Math.pow(b - mean, 2), 0) / values.length;
  return Math.sqrt(variance);
}

export function randomNormal(rand: () => number = Math.random): number {
  const u1 = 1.0 - rand();
  const u2 = 1.0 - rand();
  return Math.sqrt(-2.0 * Math.log(u1)) * Math.sin(2.0 * Math.PI * u2);
}
