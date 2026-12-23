export interface FormatDurationOptions {
  /** Show milliseconds for durations < 1s and 1-decimal seconds for durations < 1m (default: false). */
  subSecond?: boolean;
  /** Promote durations >= 24h to days (default: true). */
  includeDays?: boolean;
  /** Omit the secondary unit when it is 0, e.g. "2h" instead of "2h 0m" (default: true). */
  omitZeroSecondary?: boolean;
}

export function formatDuration(ms: number, options: FormatDurationOptions = {}): string {
  const {
    subSecond = false,
    includeDays = true,
    omitZeroSecondary = true,
  } = options;

  const safeMs = Math.max(0, ms);

  if (subSecond) {
    if (safeMs < 1000) return `${Math.floor(safeMs)}ms`;
    if (safeMs < 60_000) return `${(safeMs / 1000).toFixed(1)}s`;
  }

  const totalSeconds = Math.floor(safeMs / 1000);
  const days = includeDays ? Math.floor(totalSeconds / 86_400) : 0;
  const hours = includeDays
    ? Math.floor((totalSeconds % 86_400) / 3600)
    : Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const seconds = totalSeconds % 60;

  if (days > 0) return hours > 0 || !omitZeroSecondary ? `${days}d ${hours}h` : `${days}d`;
  if (hours > 0) return minutes > 0 || !omitZeroSecondary ? `${hours}h ${minutes}m` : `${hours}h`;
  if (minutes > 0) return seconds > 0 || !omitZeroSecondary ? `${minutes}m ${seconds}s` : `${minutes}m`;
  return `${seconds}s`;
}

export function formatDurationBetween(
  from?: string,
  to?: string,
  options?: FormatDurationOptions,
  fallback = '...',
): string {
  if (!from || !to) return fallback;
  const ms = new Date(to).getTime() - new Date(from).getTime();
  if (Number.isNaN(ms)) return fallback;
  return formatDuration(ms, options);
}
