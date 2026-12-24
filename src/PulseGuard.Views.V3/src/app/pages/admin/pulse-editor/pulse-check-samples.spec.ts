import { PulseCheckType } from '../../../models/admin.model';
import { PULSE_CHECK_SAMPLES, resolvePulseCheckSample } from './pulse-check-samples';

function parseBody(body: string): unknown {
  return JSON.parse(body);
}

function isSubset(expected: unknown, actual: unknown): boolean {
  if (expected === null || typeof expected !== 'object' || Array.isArray(expected)) {
    return Object.is(expected, actual);
  }
  if (actual === null || typeof actual !== 'object' || Array.isArray(actual)) {
    return false;
  }
  const expectedRecord = expected as Record<string, unknown>;
  const actualRecord = actual as Record<string, unknown>;
  return Object.keys(expectedRecord).every(
    (key) => key in actualRecord && isSubset(expectedRecord[key], actualRecord[key]),
  );
}

describe('PULSE_CHECK_SAMPLES', () => {
  it('defines a sample for every PulseCheckType with non-empty fields', () => {
    for (const type of Object.values(PulseCheckType)) {
      const definition = PULSE_CHECK_SAMPLES[type];
      expect(definition, type).toBeDefined();
      expect(definition.type).toBe(type);
      expect(definition.title).toBeTruthy();
      expect(definition.icon).toBeTruthy();
      expect(definition.badgeClass).toBeTruthy();
      expect(definition.summary).toBeTruthy();
      expect(definition.passRule).toBeTruthy();
      expect(definition.healthy.body).toBeTruthy();
      expect(definition.healthy.contentType).toBeTruthy();
      expect(definition.failing.body).toBeTruthy();
      expect(definition.failing.contentType).toBeTruthy();
    }
  });

  it('has valid JSON bodies for HealthApi, StatusApi and Json defaults', () => {
    for (const type of [PulseCheckType.HealthApi, PulseCheckType.StatusApi, PulseCheckType.Json]) {
      const definition = PULSE_CHECK_SAMPLES[type];
      expect(() => parseBody(definition.healthy.body), `${type} healthy`).not.toThrow();
      expect(() => parseBody(definition.failing.body), `${type} failing`).not.toThrow();
    }
  });
});

describe('resolvePulseCheckSample for Json', () => {
  it('returns default samples with a hint for an empty comparison value', () => {
    for (const value of [undefined, null, '', '   ']) {
      const resolved = resolvePulseCheckSample(PulseCheckType.Json, value);
      expect(resolved.usesCustomComparison).toBe(false);
      expect(resolved.comparisonHint).toBeTruthy();
      expect(resolved.comparisonError).toBeUndefined();
      expect(resolved.healthy).toEqual(PULSE_CHECK_SAMPLES[PulseCheckType.Json].healthy);
      expect(resolved.failing).toEqual(PULSE_CHECK_SAMPLES[PulseCheckType.Json].failing);
    }
  });

  it('builds healthy sample as a superset and failing sample that breaks the subset', () => {
    const expected = { status: 'ok', region: 'eu' };
    const resolved = resolvePulseCheckSample(PulseCheckType.Json, JSON.stringify(expected));

    expect(resolved.usesCustomComparison).toBe(true);
    expect(resolved.comparisonHint).toBeTruthy();
    expect(resolved.comparisonError).toBeUndefined();

    const healthy = parseBody(resolved.healthy.body);
    expect(isSubset(expected, healthy)).toBe(true);
    expect(healthy).toHaveProperty('version');
    expect(healthy).toHaveProperty('timestamp');

    const failing = parseBody(resolved.failing.body);
    expect(isSubset(expected, failing)).toBe(false);
  });

  it('falls back to defaults with an error for invalid JSON', () => {
    const resolved = resolvePulseCheckSample(PulseCheckType.Json, '{status: ok');
    expect(resolved.usesCustomComparison).toBe(false);
    expect(resolved.comparisonError).toBeTruthy();
    expect(resolved.healthy).toEqual(PULSE_CHECK_SAMPLES[PulseCheckType.Json].healthy);
  });

  it.each(['[1,2]', '"hello"', 'null', '42', 'true'])(
    'falls back to defaults with an error for non-object JSON %s',
    (value) => {
      const resolved = resolvePulseCheckSample(PulseCheckType.Json, value);
      expect(resolved.usesCustomComparison).toBe(false);
      expect(resolved.comparisonError).toContain('valid JSON object');
      expect(resolved.failing).toEqual(PULSE_CHECK_SAMPLES[PulseCheckType.Json].failing);
    },
  );
});

describe('resolvePulseCheckSample for Contains', () => {
  it('returns default samples with a hint for an empty comparison value', () => {
    for (const value of [undefined, '', '  ']) {
      const resolved = resolvePulseCheckSample(PulseCheckType.Contains, value);
      expect(resolved.usesCustomComparison).toBe(false);
      expect(resolved.comparisonHint).toBeTruthy();
      expect(resolved.healthy).toEqual(PULSE_CHECK_SAMPLES[PulseCheckType.Contains].healthy);
    }
  });

  it('embeds the substring in healthy and omits it from failing', () => {
    const custom = 'MyCustomMarker';
    const resolved = resolvePulseCheckSample(PulseCheckType.Contains, custom);

    expect(resolved.usesCustomComparison).toBe(true);
    expect(resolved.comparisonHint).toBeTruthy();
    expect(resolved.healthy.body).toContain(custom);
    expect(resolved.failing.body).not.toContain(custom);
  });

  it('chooses a failing body that avoids a substring matching the default failing text', () => {
    const resolved = resolvePulseCheckSample(PulseCheckType.Contains, 'unavailable');

    expect(resolved.healthy.body).toContain('unavailable');
    expect(resolved.failing.body).not.toContain('unavailable');
  });
});
