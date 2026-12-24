import { PulseCheckType } from '../../../models/admin.model';

export interface PulseCheckSamplePayload {
  statusCode: number;
  statusText: string;
  contentType: string;
  body: string;
  note?: string;
}

export interface PulseCheckSampleDefinition {
  type: PulseCheckType;
  title: string;
  icon: string;
  badgeClass: string;
  summary: string;
  passRule: string;
  validStates?: readonly string[];
  healthy: PulseCheckSamplePayload;
  failing: PulseCheckSamplePayload;
}

export interface ResolvedPulseCheckSample {
  definition: PulseCheckSampleDefinition;
  healthy: PulseCheckSamplePayload;
  failing: PulseCheckSamplePayload;
  comparisonHint?: string;
  comparisonError?: string;
  usesCustomComparison: boolean;
}

const HEALTH_STATES = ['Healthy', 'Degraded', 'Unhealthy', 'TimedOut', 'Unknown'] as const;

const JSON_CONTENT_TYPE = 'application/json';
const TEXT_CONTENT_TYPE = 'text/plain';

const JSON_DEFAULT_HEALTHY = { status: 'Healthy', version: '1.0.0' };
const JSON_DEFAULT_FAILING = { status: 'Unhealthy', version: '1.0.0' };

const CONTAINS_FAILING_CANDIDATES = ['Service unavailable', 'FAIL', 'Error: request failed', 'down'];

export const PULSE_CHECK_SAMPLES: Record<PulseCheckType, PulseCheckSampleDefinition> = {
  [PulseCheckType.HealthApi]: {
    type: PulseCheckType.HealthApi,
    title: 'HealthApi',
    icon: 'bi-heart-pulse',
    badgeClass: 'bg-success',
    summary: 'Parses a JSON health report with a top-level "state", optional "message", and "dependencies".',
    passRule: 'Passes only when the top-level "state" is "Healthy" (case-insensitive string or enum number).',
    validStates: HEALTH_STATES,
    healthy: {
      statusCode: 200,
      statusText: 'OK',
      contentType: JSON_CONTENT_TYPE,
      body: JSON.stringify(
        {
          state: 'Healthy',
          message: 'All systems operational',
          dependencies: [{ name: 'database', state: 'Healthy' }],
        },
        null,
        2,
      ),
    },
    failing: {
      statusCode: 503,
      statusText: 'Service Unavailable',
      contentType: JSON_CONTENT_TYPE,
      body: JSON.stringify(
        {
          state: 'Unhealthy',
          message: 'One or more dependencies are unavailable',
          dependencies: [
            { name: 'database', state: 'Healthy' },
            { name: 'cache', state: 'Unhealthy' },
          ],
        },
        null,
        2,
      ),
    },
  },
  [PulseCheckType.HealthCheck]: {
    type: PulseCheckType.HealthCheck,
    title: 'HealthCheck',
    icon: 'bi-heart-pulse',
    badgeClass: 'bg-success',
    summary: 'Reads a plain-text body containing a single health state name.',
    passRule: 'Passes only when the body parses as "Healthy" (case-insensitive).',
    validStates: HEALTH_STATES,
    healthy: {
      statusCode: 200,
      statusText: 'OK',
      contentType: TEXT_CONTENT_TYPE,
      body: 'Healthy',
    },
    failing: {
      statusCode: 503,
      statusText: 'Service Unavailable',
      contentType: TEXT_CONTENT_TYPE,
      body: 'Unhealthy',
    },
  },
  [PulseCheckType.StatusApi]: {
    type: PulseCheckType.StatusApi,
    title: 'StatusApi',
    icon: 'bi-check-circle',
    badgeClass: 'bg-info text-dark',
    summary:
      'Reads a JSON status report with per-component entries. "entries" or "details" are supported for the component list.',
    passRule: 'Passes only when the top-level "status" is "Healthy". Component entries are informational.',
    validStates: HEALTH_STATES,
    healthy: {
      statusCode: 200,
      statusText: 'OK',
      contentType: JSON_CONTENT_TYPE,
      body: JSON.stringify(
        {
          status: 'Healthy',
          entries: {
            database: { status: 'Healthy' },
            cache: { status: 'Healthy' },
          },
        },
        null,
        2,
      ),
    },
    failing: {
      statusCode: 503,
      statusText: 'Service Unavailable',
      contentType: JSON_CONTENT_TYPE,
      body: JSON.stringify(
        {
          status: 'Unhealthy',
          entries: {
            database: { status: 'Healthy' },
            cache: { status: 'Unhealthy' },
          },
        },
        null,
        2,
      ),
    },
  },
  [PulseCheckType.StatusCode]: {
    type: PulseCheckType.StatusCode,
    title: 'StatusCode',
    icon: 'bi-check-circle',
    badgeClass: 'bg-info text-dark',
    summary: 'Checks only the HTTP status code. The body is ignored on success and saved as details on failure.',
    passRule: 'Passes on any HTTP 2xx status code.',
    healthy: {
      statusCode: 200,
      statusText: 'OK',
      contentType: TEXT_CONTENT_TYPE,
      body: 'OK',
    },
    failing: {
      statusCode: 503,
      statusText: 'Service Unavailable',
      contentType: TEXT_CONTENT_TYPE,
      body: 'Service Unavailable',
    },
  },
  [PulseCheckType.Json]: {
    type: PulseCheckType.Json,
    title: 'Json',
    icon: 'bi-braces',
    badgeClass: 'bg-warning text-dark',
    summary: 'Checks that a JSON object response contains the expected key/value pairs.',
    passRule:
      'Passes when the response JSON object contains every key/value pair from Comparison Value (JSON subset match). Extra properties are allowed.',
    healthy: {
      statusCode: 200,
      statusText: 'OK',
      contentType: JSON_CONTENT_TYPE,
      body: JSON.stringify(JSON_DEFAULT_HEALTHY, null, 2),
    },
    failing: {
      statusCode: 200,
      statusText: 'OK',
      contentType: JSON_CONTENT_TYPE,
      body: JSON.stringify(JSON_DEFAULT_FAILING, null, 2),
    },
  },
  [PulseCheckType.Contains]: {
    type: PulseCheckType.Contains,
    title: 'Contains',
    icon: 'bi-search',
    badgeClass: 'bg-warning text-dark',
    summary: 'Checks that a text or HTML response contains an exact substring.',
    passRule: 'Passes when the response body contains the exact Comparison Value substring (case-sensitive).',
    healthy: {
      statusCode: 200,
      statusText: 'OK',
      contentType: TEXT_CONTENT_TYPE,
      body: 'Service is running',
    },
    failing: {
      statusCode: 503,
      statusText: 'Service Unavailable',
      contentType: TEXT_CONTENT_TYPE,
      body: CONTAINS_FAILING_CANDIDATES[0],
    },
  },
};

export function resolvePulseCheckSample(
  type: PulseCheckType,
  comparisonValue?: string | null,
): ResolvedPulseCheckSample {
  const definition = PULSE_CHECK_SAMPLES[type];
  const base: ResolvedPulseCheckSample = {
    definition,
    healthy: definition.healthy,
    failing: definition.failing,
    usesCustomComparison: false,
  };

  if (type === PulseCheckType.Json) {
    return resolveJson(base, comparisonValue);
  }

  if (type === PulseCheckType.Contains) {
    return resolveContains(base, comparisonValue);
  }

  return base;
}

function resolveJson(
  base: ResolvedPulseCheckSample,
  comparisonValue?: string | null,
): ResolvedPulseCheckSample {
  const raw = comparisonValue?.trim() ?? '';
  if (!raw) {
    return {
      ...base,
      comparisonHint:
        'Enter a JSON object. The check passes when the response contains every key/value pair in it; extra properties are allowed.',
    };
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return {
      ...base,
      comparisonError: 'Preview requires a valid JSON object, e.g. {"status":"ok"}.',
    };
  }

  if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return {
      ...base,
      comparisonError: 'Preview requires a valid JSON object, e.g. {"status":"ok"}.',
    };
  }

  const expected = parsed as Record<string, unknown>;
  const keys = Object.keys(expected);

  const healthyBody: Record<string, unknown> = { ...expected };
  if (!('version' in healthyBody)) {
    healthyBody['version'] = '1.0.0';
  }
  if (!('timestamp' in healthyBody)) {
    healthyBody['timestamp'] = '2026-01-01T00:00:00Z';
  }

  const failingBody: Record<string, unknown> = { ...expected };
  if (keys.length > 0) {
    const firstKey = keys[0];
    failingBody[firstKey] = mismatchValue(expected[firstKey]);
  }

  return {
    ...base,
    healthy: {
      ...base.healthy,
      body: JSON.stringify(healthyBody, null, 2),
    },
    failing: {
      ...base.failing,
      body: JSON.stringify(failingBody, null, 2),
      note: keys.length > 0 ? `"${keys[0]}" differs from Comparison Value, so the check fails.` : undefined,
    },
    comparisonHint:
      keys.length > 0
        ? 'The response must contain every key/value pair above; extra properties are allowed.'
        : 'An empty object matches any JSON object response.',
    usesCustomComparison: true,
  };
}

function mismatchValue(value: unknown): unknown {
  if (typeof value === 'string') {
    return `${value}-mismatch`;
  }
  if (typeof value === 'number') {
    return value + 1;
  }
  if (typeof value === 'boolean') {
    return !value;
  }
  return 'unexpected';
}

function resolveContains(
  base: ResolvedPulseCheckSample,
  comparisonValue?: string | null,
): ResolvedPulseCheckSample {
  if (!comparisonValue || !comparisonValue.trim()) {
    return {
      ...base,
      comparisonHint:
        'Enter an exact text fragment. The check passes when the response body contains it (case-sensitive).',
    };
  }

  const failingBody =
    CONTAINS_FAILING_CANDIDATES.find((candidate) => !candidate.includes(comparisonValue)) ?? '';

  return {
    ...base,
    healthy: {
      ...base.healthy,
      body: `Service is running\n${comparisonValue}`,
    },
    failing: {
      ...base.failing,
      body: failingBody,
    },
    comparisonHint: 'The response body must contain this exact text (case-sensitive).',
    usesCustomComparison: true,
  };
}
