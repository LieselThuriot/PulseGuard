import { TimeAgoPipe } from './time-ago.pipe';

describe('TimeAgoPipe', () => {
  const NOW = new Date('2026-06-01T12:00:00Z').getTime();
  let pipe: TimeAgoPipe;

  function ago(ms: number): string {
    return new Date(NOW - ms).toISOString();
  }

  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(NOW);
    pipe = new TimeAgoPipe();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('should return an empty string for missing values', () => {
    expect(pipe.transform(null)).toBe('');
    expect(pipe.transform(undefined)).toBe('');
    expect(pipe.transform('')).toBe('');
  });

  it('should return "just now" for timestamps in the future', () => {
    expect(pipe.transform(new Date(NOW + 60_000).toISOString())).toBe('just now');
  });

  it('should return "just now" for timestamps less than a minute old', () => {
    expect(pipe.transform(ago(0))).toBe('just now');
    expect(pipe.transform(ago(59_999))).toBe('just now');
  });

  it('should use singular and plural minute labels', () => {
    expect(pipe.transform(ago(60_000))).toBe('1 minute ago');
    expect(pipe.transform(ago(59 * 60_000))).toBe('59 minutes ago');
  });

  it('should use singular and plural hour labels', () => {
    expect(pipe.transform(ago(60 * 60_000))).toBe('1 hour ago');
    expect(pipe.transform(ago(23 * 60 * 60_000))).toBe('23 hours ago');
  });

  it('should use singular and plural day labels', () => {
    expect(pipe.transform(ago(24 * 60 * 60_000))).toBe('1 day ago');
    expect(pipe.transform(ago(3 * 24 * 60 * 60_000))).toBe('3 days ago');
  });
});
