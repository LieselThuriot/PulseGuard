import { PulseCheckResultDetail } from '../../../models/pulse-detail.model';
import { PulseStates } from '../../../models/pulse-states.enum';

export interface PulseStatItem {
  label: string;
  icon: string;
  value: string;
  colorClass?: string;
}

export function computePulseStats(items: readonly PulseCheckResultDetail[]): PulseStatItem[] {
  if (!items.length) {
    return [
      { label: 'Average', icon: 'bi-stopwatch', value: '...' },
      { label: 'Slowest', icon: 'bi-speedometer2', value: '...' },
      { label: 'Uptime', icon: 'bi-check-all', value: '...' },
      { label: 'Error Rate', icon: 'bi-bug', value: '...' },
      { label: 'Time-out Rate', icon: 'bi-clock-history', value: '...' },
      { label: 'Volatility', icon: 'bi-arrow-down-up', value: '...' },
    ];
  }

  const withElapsed = items.filter((i) => i.elapsedMilliseconds != null && i.elapsedMilliseconds > 0);
  const avgMs = withElapsed.length > 0
    ? withElapsed.reduce((sum, i) => sum + (i.elapsedMilliseconds ?? 0), 0) / withElapsed.length
    : 0;
  const average = avgMs > 0 ? `${avgMs.toFixed(0)} ms` : 'N/A';

  const maxMs = withElapsed.reduce((m, i) => Math.max(m, i.elapsedMilliseconds ?? 0), 0);
  const slowest = maxMs > 0 ? `${maxMs.toFixed(0)} ms` : 'N/A';

  const total = items.length;
  const healthy = items.filter((i) => i.state === PulseStates.Healthy).length;
  const unhealthy = items.filter((i) => i.state === PulseStates.Unhealthy).length;
  const timedOut = items.filter((i) => i.state === PulseStates.TimedOut).length;

  const uptime = `${((healthy / total) * 100).toFixed(2)}%`;
  const errorRate = `${((unhealthy / total) * 100).toFixed(2)}%`;
  const timeoutRate = `${((timedOut / total) * 100).toFixed(2)}%`;

  // Volatility: count of state transitions divided by total intervals
  let transitions = 0;
  for (let i = 1; i < items.length; i++) {
    if (items[i].state !== items[i - 1].state) transitions++;
  }
  const volatility = total > 1 ? `${((transitions / (total - 1)) * 100).toFixed(2)}%` : 'N/A';

  return [
    { label: 'Average', icon: 'bi-stopwatch', value: average },
    { label: 'Slowest', icon: 'bi-speedometer2', value: slowest },
    { label: 'Uptime', icon: 'bi-check-all', value: uptime },
    { label: 'Error Rate', icon: 'bi-bug', value: errorRate },
    { label: 'Time-out Rate', icon: 'bi-clock-history', value: timeoutRate },
    { label: 'Volatility', icon: 'bi-arrow-down-up', value: volatility },
  ];
}
