import { computePulseStats } from './pulse-stats.util';
import { PulseCheckResultDetail } from '../../../models/pulse-detail.model';
import { PulseStates } from '../../../models/pulse-states.enum';

function byLabel(stats: ReturnType<typeof computePulseStats>, label: string): string {
  return stats.find((s) => s.label === label)?.value ?? '';
}

describe('computePulseStats', () => {
  it('returns placeholder values for empty input', () => {
    const stats = computePulseStats([]);
    expect(stats).toHaveLength(6);
    expect(stats.map((s) => s.label)).toEqual([
      'Average',
      'Slowest',
      'Uptime',
      'Error Rate',
      'Time-out Rate',
      'Volatility',
    ]);
    for (const stat of stats) {
      expect(stat.value).toBe('...');
    }
  });

  it('computes latency, uptime, error, timeout, and volatility correctly', () => {
    const items: PulseCheckResultDetail[] = [
      { timestamp: 1, state: PulseStates.Healthy, elapsedMilliseconds: 100 },
      { timestamp: 2, state: PulseStates.Healthy, elapsedMilliseconds: 200 },
      { timestamp: 3, state: PulseStates.Unhealthy, elapsedMilliseconds: 300 },
      { timestamp: 4, state: PulseStates.TimedOut, elapsedMilliseconds: 600 },
    ];

    const stats = computePulseStats(items);
    expect(byLabel(stats, 'Average')).toBe('300 ms');
    expect(byLabel(stats, 'Slowest')).toBe('600 ms');
    expect(byLabel(stats, 'Uptime')).toBe('50.00%');
    expect(byLabel(stats, 'Error Rate')).toBe('25.00%');
    expect(byLabel(stats, 'Time-out Rate')).toBe('25.00%');
    // Transitions: H->H (0), H->U (1), U->T (1) => 2 / 3 = 66.67%
    expect(byLabel(stats, 'Volatility')).toBe('66.67%');
  });

  it('returns N/A for latency when elapsedMilliseconds is missing or zero, and N/A for single-item volatility', () => {
    const items: PulseCheckResultDetail[] = [
      { timestamp: 1, state: PulseStates.Healthy, elapsedMilliseconds: 0 },
    ];

    const stats = computePulseStats(items);
    expect(byLabel(stats, 'Average')).toBe('N/A');
    expect(byLabel(stats, 'Slowest')).toBe('N/A');
    expect(byLabel(stats, 'Uptime')).toBe('100.00%');
    expect(byLabel(stats, 'Error Rate')).toBe('0.00%');
    expect(byLabel(stats, 'Time-out Rate')).toBe('0.00%');
    expect(byLabel(stats, 'Volatility')).toBe('N/A');
  });
});
