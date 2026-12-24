<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://lieselthuriot.github.io/PulseGuard/pulseguard-wordmark-dark.svg" />
    <source media="(prefers-color-scheme: light)" srcset="https://lieselthuriot.github.io/PulseGuard/pulseguard-wordmark-light.svg" />
    <img src="https://lieselthuriot.github.io/PulseGuard/pulseguard-wordmark-dark.svg" alt="PulseGuard" width="420" />
  </picture>
</p>

<p align="center">
  Self-hosted health monitoring, resource telemetry, and deployment tracking.<br />
  Built with <strong>.NET 11</strong>, <strong>Angular 22</strong>, and <strong>Azure Storage</strong>. No SQL database required.
</p>

## Features

- HTTP pulse checks in 6 formats (`HealthApi`, `StatusApi`, `HealthCheck`, `StatusCode`, `Json`, `Contains`), with custom headers, timeouts, degraded thresholds, and optional SSL bypass.
- Azure and Azure DevOps agents for Application Insights / Log Analytics metrics (CPU, memory, I/O) and deployment history across Web Apps, YAML pipelines, and classic releases.
- Live Angular 22 dashboard over SSE with incident filtering, D3 charts, URL-synced history heatmaps, forecasting, and themes.
- Admin UI for checks, webhooks, credentials, users, and API keys, with sample-response previews and a Discover picker for Azure and DevOps resources.
- Webhooks on all events, state changes, or consecutive failure thresholds.
- Multi-instance scale-out on Azure Storage queues with Managed Identity and shared Data Protection keys.
- OpenTelemetry export for traces, metrics, and logs via OTLP or Azure Monitor.

## Quick start

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/)
- [Node.js](https://nodejs.org/) `22.22.3+`, `24.15+`, or `26+` and `npm 12.2+` (for the Angular UI)
- [Azurite](https://learn.microsoft.com/azure/storage/common/storage-use-azurite) (or an Azure Storage account)

### Run locally

1. **Start Azurite** (Table, Blob, and Queue storage):
   ```bash
   npx azurite
   ```

2. **Build the Angular frontend** (`src/PulseGuard.Views.V3`):
   ```bash
   cd src/PulseGuard.Views.V3
   npm install
   npm run build
   ```
   *(For frontend development with live rebuilds, use `npm run watch` or `npm start`.)*

3. **Run PulseGuard**:
   ```bash
   dotnet run --project src/PulseGuard
   ```

`appsettings.Development.json` is preconfigured with `UseDevelopmentStorage=true` and `pulse:createStorageIfNotExists: true`, so tables, blobs, and queues are created automatically on first run. OpenAPI and Scalar docs are also enabled in Development.

## Monitoring capabilities

### Pulse checks

Pulse checks send HTTP `GET` requests against your endpoints and report one of four states: `Healthy`, `Degraded`, `Unhealthy`, or `TimedOut`. Each check supports configurable timeouts, degraded thresholds, custom headers, and optional SSL bypass. Healthy payloads are discarded to keep storage lean.

| Type | How it evaluates the response |
| --- | --- |
| `HealthApi` | Parses JSON with `state` (`Healthy`, `Degraded`, `Unhealthy`, `TimedOut`), optional `message`, and optional `dependencies`. |
| `StatusApi` | Parses JSON with root `status` and optional `details` / `entries` (standard ASP.NET Core health JSON shape). |
| `HealthCheck` | Expects a plain-text state token (e.g. `Healthy`, `Degraded`, `Unhealthy`). |
| `StatusCode` | Succeeds on any HTTP `2xx` status; captures the body on failure for diagnostics. |
| `Json` | Structural subset match using `System.Text.Json`. Passes when the response JSON contains the `ComparisonValue` JSON fragment. |
| `Contains` | Case-sensitive substring check for `ComparisonValue` in the response body. |

Custom headers use the format `Name:Value;Another-Header:OtherValue` (no trailing semicolon). The Admin **Pulse Editor** has a collapsible **Sample Response** panel with Healthy/Failing toggles and live `ComparisonValue` previews for `Json` and `Contains`.

### Agent checks

Agent checks query external telemetry and deployment platforms on a schedule:

| Type | What it tracks | Auth / Permissions |
| --- | --- | --- |
| `ApplicationInsights` | CPU %, Memory %, and I/O over the last 10 minutes via the App Insights Logs API. | API key header (e.g. `x-api-key:<key>`) or configured credential. |
| `LogAnalyticsWorkspace` | CPU %, Memory %, and I/O for multiple apps (`AppRoleName`) in one workspace query. | App's Azure credential with **Log Analytics Reader** on the workspace. |
| `WebAppDeployment` | Azure App Service deployment history and status (2-hour rolling window) via ARM. | App's Azure credential with **Reader** on the Web App. |
| `DevOpsDeployment` | Azure DevOps YAML pipeline environment deployments (2-hour window), enriched with build metadata. | PAT or credential with **Read** access to Environments, Deployments, and Builds. |
| `DevOpsRelease` | Azure DevOps classic Release pipeline stage deployments (2-hour window). | PAT or credential with **Read** access to Releases. |

The Admin **Agent Editor** includes a **Discover / Manual** picker so you can browse Azure subscriptions, Log Analytics workspaces and apps, Web Apps, and Azure DevOps organizations, projects, pipelines, environments, and release stages directly.

### Webhooks & alert thresholds

Webhooks POST notifications to external systems and can be filtered by `Group` / `Name` and `Type`:

- **`All`**: Triggered for any webhook event.
- **`StateChange`**: Triggered when a pulse transitions between states (e.g. `Healthy` ↔ `Unhealthy`).
- **`ThresholdBreach`**: Triggered when consecutive failures reach `Pulse:AlertThreshold` (default: `5`), emitting a critical log and sending the failure count and first-failure timestamp.

```json
{
  "Pulse": {
    "AlertThreshold": 3
  }
}
```

## API & authentication

### Endpoints

| Endpoint | Description |
| --- | --- |
| `/health` | Liveness and health check for monitors and App Service health probes. |
| `/warmup` | Anonymous warmup probe for App Service (`WEBSITE_WARMUP_PATH`, `WEBSITE_SWAP_WARMUP_PING_PATH`). Loads the Data Protection key ring and queries Table storage, returning `503` if either fails. |
| `health/query` | Aggregated health summary for a list of check IDs. |
| `health/query/details` | Per-check JSON state (`group`, `name`, `state`, and last elapsed time) for one or more check IDs. |
| `pulses/list` | Lists all configured check identifiers sorted by group and name. |

OpenAPI 3.2 and Scalar docs (including SSE event payload schemas) are enabled in `Development`.

### OpenID Connect (OIDC)

Configure `Authentication` in `appsettings.json` (or environment variables) to enable OIDC sign-in:

```json
{
  "Authentication": {
    "Authority": "https://your-idp.example.com/oidc/",
    "Id": "your-client-id",
    "Secret": "your-client-secret",
    "Scopes": "",
    "UserIdClaim": "sub"
  }
}
```

### API keys

Administrators with the `ApiKeys` role can create, list, and revoke API keys (optional expiry up to 365 days) from the Admin UI or `api/1.0/admin/api-keys`. Clients authenticate by sending the key in the `x-api-key` header. Keys are stored as SHA-256 hashes and validated keys are cached for one minute.

## Production & scaling

### Storage & Azure identity

PulseGuard stores all state, history, and queues in Azure Storage.

- **Passwordless (recommended)**: Set `PulseStore` (for example, as an environment variable) to your storage account name. This takes precedence over `ConnectionStrings:PulseStore` and uses the app's Azure credential for Table, Blob, and Queue clients.
- **Connection string**: Set `ConnectionStrings:PulseStore` to a storage connection string.
- **Auto-creation**: Set `pulse:CreateStorageIfNotExists` to `true` to create missing tables, blobs, and queues on startup (off by default outside Development).

Storage (when `PulseStore` is an account name), Data Protection, `WebAppDeployment`, `LogAnalyticsWorkspace`, and Admin Discovery all share one Azure credential. On Azure App Service (`WEBSITE_INSTANCE_ID` set) without `AZURE_CLIENT_SECRET`, PulseGuard uses `ManagedIdentityCredential` (user-assigned if `AZURE_CLIENT_ID` is set, otherwise system-assigned). Everywhere else it falls back to `DefaultAzureCredential`.

### Running multiple instances

All instances sharing the same storage account act as one deployment, so each environment needs its own storage account.

- On each interval, one instance claims the tick in the `State` table, enqueues one job per pulse check (and agent group) onto `checkjobs`, and runs periodic cleanup. If an instance's clock runs ahead, it can leave a claim in the future and pause scheduling until that time passes (logged as a warning). Delete the `schedule` row from `State` to recover immediately.
- Every instance pulls from `checkjobs` up to `SimultaneousPulses` at a time and writes results directly. Jobs interrupted on shutdown are picked up by another instance; failed jobs wait until the next interval.
- Every instance processes outgoing webhooks from the shared `webhooks` queue.
- Live updates (SSE) poll the `RecentPulses` table while clients are connected, so they work across instances with a few seconds of lag.
- To share sign-in cookies across instances, restarts, and slot swaps, set `DataProtection:BlobUri` and `DataProtection:KeyId` to store ASP.NET Core Data Protection keys in Blob Storage wrapped with an Azure Key Vault key.
- Configure queue polling with `pulse:QueuePollingSeconds` (default `10`).

## Observability (OpenTelemetry)

PulseGuard uses OpenTelemetry for its own traces, metrics, and logs. The exporter is selected at startup:

| Setting | Exporter |
| --- | --- |
| `OTEL_EXPORTER_OTLP_ENDPOINT` set | **OTLP** (e.g. Grafana Cloud, Jaeger, Collector), configured via standard `OTEL_EXPORTER_OTLP_*` variables (`OTEL_EXPORTER_OTLP_HEADERS`, `OTEL_EXPORTER_OTLP_PROTOCOL`, etc.) |
| Otherwise, `APPLICATIONINSIGHTS_CONNECTION_STRING` set | **Azure Monitor** OpenTelemetry exporter |
| Neither | No telemetry exported |

Traces cover incoming requests, outgoing `HttpClient` calls, and Azure SDK operations (`/health` and `/warmup` are excluded). Metrics cover ASP.NET Core, `HttpClient`, .NET runtime and process, `MemoryCache` (`Microsoft.Extensions.Caching.Memory.MemoryCache`), and the `PulseGuard` meter:

| Instrument | Tags | Meaning |
| --- | --- | --- |
| `pulseguard.check.duration` (histogram, s) | `pulseguard.check.type`, `pulseguard.check.state` | Duration of pulse checks by type and resulting state |
| `pulseguard.check.result_duration` (histogram, s, no buckets) | `pulseguard.check.group`, `pulseguard.check.name`, `pulseguard.check.state` | Per-check count and average duration by group, name, and state |
| `pulseguard.check.state_changes` | `pulseguard.check.state` | Checks whose state, message, or error changed |
| `pulseguard.check.alert_thresholds` | | Checks that reached `AlertThreshold` |
| `pulseguard.agent.duration` (histogram, s) | `pulseguard.agent.type`, `pulseguard.outcome` | Agent check run duration |
| `pulseguard.jobs.scheduled` | `pulseguard.job.kind` | Check jobs queued per interval |
| `pulseguard.jobs.processed` | `pulseguard.outcome` | Check jobs processed (`completed`, `expired`, `failed`, `released`) |
| `pulseguard.webhooks.sent` | `pulseguard.webhook.event`, `pulseguard.outcome` | Webhook deliveries |

Logs are exported from `Warning` and up via `Logging:OpenTelemetry:LogLevel` in `appsettings.json` (console logging still uses `Logging:LogLevel`). For resource attributes, PulseGuard defaults `service.name` to `pulseguard`, sets `service.version` and `service.instance.id`, runs host/cloud/App Service detectors, and applies `OTEL_SERVICE_NAME` and `OTEL_RESOURCE_ATTRIBUTES` last so they override detected values.

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for the full release history.
