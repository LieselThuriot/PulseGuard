import { formatDuration, formatDurationBetween } from './duration.util';

describe('formatDuration', () => {
  describe('default options (overview semantics)', () => {
    it('formats seconds and clamps negative durations to 0s', () => {
      expect(formatDuration(-5000)).toBe('0s');
      expect(formatDuration(0)).toBe('0s');
      expect(formatDuration(45_000)).toBe('45s');
    });

    it('formats minutes and omits zero seconds', () => {
      expect(formatDuration(60_000)).toBe('1m');
      expect(formatDuration(90_000)).toBe('1m 30s');
    });

    it('formats hours and omits zero minutes', () => {
      expect(formatDuration(3_600_000)).toBe('1h');
      expect(formatDuration(5_400_000)).toBe('1h 30m');
    });

    it('formats days and omits zero hours', () => {
      expect(formatDuration(86_400_000)).toBe('1d');
      expect(formatDuration(90_000_000)).toBe('1d 1h');
    });
  });

  describe('log-entries semantics (subSecond, no days, keep zero secondary)', () => {
    const logOpts = { subSecond: true, includeDays: false, omitZeroSecondary: false };

    it('formats sub-second and sub-minute durations with ms and decimal seconds', () => {
      expect(formatDuration(450, logOpts)).toBe('450ms');
      expect(formatDuration(2_500, logOpts)).toBe('2.5s');
    });

    it('keeps zero secondary units and does not promote to days', () => {
      expect(formatDuration(60_000, logOpts)).toBe('1m 0s');
      expect(formatDuration(90_000, logOpts)).toBe('1m 30s');
      expect(formatDuration(3_600_000, logOpts)).toBe('1h 0m');
      expect(formatDuration(90_000_000, logOpts)).toBe('25h 0m');
    });
  });
});

describe('formatDurationBetween', () => {
  it('returns fallback when from or to is missing or invalid', () => {
    expect(formatDurationBetween(undefined, '2025-01-01T00:01:00.000Z')).toBe('...');
    expect(formatDurationBetween('2025-01-01T00:00:00.000Z', undefined)).toBe('...');
    expect(formatDurationBetween('not-a-date', '2025-01-01T00:01:00.000Z')).toBe('...');
  });

  it('computes and formats duration between ISO timestamps', () => {
    expect(
      formatDurationBetween(
        '2025-01-01T00:00:00.000Z',
        '2025-01-01T00:01:30.000Z',
        { subSecond: true, includeDays: false, omitZeroSecondary: false },
      ),
    ).toBe('1m 30s');
  });
});
