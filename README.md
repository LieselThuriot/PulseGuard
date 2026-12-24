<p align="center">
  <img src="https://lieselthuriot.github.io/PulseGuard/pulseguard.svg" alt="PulseGuard" width="300" />
</p>

<h1 align="center">PulseGuard</h1>

<p align="center">
  <strong>Lightweight, self-hosted health monitoring, resource telemetry, and deployment tracking.</strong><br />
  Built with <strong>.NET 11</strong>, <strong>Angular 22</strong>, and <strong>Azure Storage</strong> — no SQL database required.
</p>

---

## Key Features

- **Synthetic Pulse Checks**: Monitor HTTP endpoints with 6 check types (`HealthApi`, `StatusApi`, `HealthCheck`, `StatusCode`, `Json`, `Contains`), configurable timeouts, degraded thresholds, custom headers, and optional SSL bypass.
- **Azure & DevOps Agent Checks**: Pull CPU, memory, and I/O metrics from Application Insights or Log Analytics Workspaces, and track deployment history across Azure Web Apps and Azure DevOps pipelines & releases.
- **Real-Time Dashboard**: Angular 22 SPA with live SSE streaming, overview incident filtering, D3 response & metrics charts, URL-synced history heatmaps, forecasting, and selectable themes.
- **Guided Admin UI**: Manage pulses, agents, webhooks, credentials, users, and API keys — featuring live sample-response previews for pulse checks and a guided **Discover** picker for Azure & DevOps resources.
- **Webhooks & Alert Thresholds**: Notify external systems on every event, state changes, or consecutive failure threshold breaches.
- **Cloud-Native Scale-Out**: Run multiple instances backed by shared Azure Storage queues, passwordless Azure Managed Identity, and shared ASP.NET Core Data Protection keys.
- **OpenTelemetry Built-In**: Export traces, metrics (including a dedicated `PulseGuard` meter), and logs via OTLP or Azure Monitor.

---

## Quick Start

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/)
- [Node.js](https://nodejs.org/) `22.22.3+`, `24.15+`, or `26+` and `npm 12.2+` (for the Angular UI)
- [Azurite](https://learn.microsoft.com/azure/storage/common/storage-use-azurite) (or an Azure Storage account)

### Run Locally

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

---

## Monitoring Capabilities

### Pulse Checks

Pulse checks execute HTTP `GET` requests against your endpoints and report one of four states: `Healthy`, `Degraded`, `Unhealthy`, or `TimedOut`. Healthy payloads are discarded to keep storage lean.

| Type | How it evaluates the response |
| --- | --- |
| `HealthApi` | Parses JSON with `state` (`Healthy`, `Degraded`, `Unhealthy`, `TimedOut`), optional `message`, and optional `dependencies`. |
| `StatusApi` | Parses JSON with root `status` and optional `details` / `entries` (standard ASP.NET Core health JSON shape). |
| `HealthCheck` | Expects a plain-text state token (e.g. `Healthy`, `Degraded`, `Unhealthy`). |
| `StatusCode` | Succeeds on any HTTP `2xx` status; captures the body on failure for diagnostics. |
| `Json` | Structural subset match using `System.Text.Json` — passes when the response JSON contains the `ComparisonValue` JSON fragment. |
| `Contains` | Case-sensitive substring check for `ComparisonValue` in the response body. |

Custom headers can be supplied as `Name:Value;Another-Header:OtherValue` (no trailing semicolon). The Admin **Pulse Editor** includes a collapsible **Sample Response** preview panel with Healthy/Failing toggles and dynamic `ComparisonValue` previews for `Json` and `Contains`.

### Agent Checks

Agent checks query external telemetry and deployment platforms on a schedule:

| Type | What it tracks | Auth / Permissions |
| --- | --- | --- |
| `ApplicationInsights` | CPU %, Memory %, and I/O over the last 10 minutes via the App Insights Logs API. | API key header (e.g. `x-api-key:<key>`) or configured credential. |
| `LogAnalyticsWorkspace` | CPU %, Memory %, and I/O for multiple apps (`AppRoleName`) in one workspace query. | App's Azure credential with **Log Analytics Reader** on the workspace. |
| `WebAppDeployment` | Azure App Service deployment history and status (2-hour rolling window) via ARM. | App's Azure credential with **Reader** on the Web App. |
| `DevOpsDeployment` | Azure DevOps YAML pipeline environment deployments (2-hour window), enriched with build metadata. | PAT or credential with **Read** access to Environments, Deployments, and Builds. |
| `DevOpsRelease` | Azure DevOps classic Release pipeline stage deployments (2-hour window). | PAT or credential with **Read** access to Releases. |

The Admin **Agent Editor** includes a guided **Discover / Manual** picker to browse and select Azure Subscriptions, Log Analytics Workspaces, Workspace applications, Web Apps, and Azure DevOps Organizations, Projects, Environments, Build Definitions, Release Definitions, and Stages.

### Webhooks & Alert Thresholds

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

---

## API & Authentication

### Key Endpoints

- `/health` — Liveness / health check for monitors and App Service health probes.
- `/warmup` — Anonymous warmup probe for App Service (`WEBSITE_WARMUP_PATH`, `WEBSITE_SWAP_WARMUP_PING_PATH`); loads the Data Protection key ring and queries Table storage, returning `503` if either fails.
- `health/query` — Aggregated health summary for a list of check IDs.
- `health/query/details` — Per-check JSON state (`group`, `name`, `state`, and last elapsed time) for one or more check IDs.
- `pulses/list` — Lists all configured check identifiers sorted by group and name.
- **OpenAPI 3.2 / Scalar** — Available in `Development` (includes SSE event payload schemas).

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

### API Keys

Administrators with the `ApiKeys` role can create, list, and revoke API keys (optional expiry up to 365 days) from the Admin UI or `api/1.0/admin/api-keys`. Clients authenticate by sending the key in the `x-api-key` header. Keys are stored as SHA-256 hashes and validated keys are cached for one minute.

---

## Production & Scaling

### Storage & Azure Identity

PulseGuard stores all state, history, and queues in Azure Storage:

- **Passwordless (recommended)**: Set `PulseStore` (e.g. environment variable) to your **storage account name**. It takes precedence over `ConnectionStrings:PulseStore` and uses the app's Azure credential for Table, Blob, and Queue clients.
- **Connection string**: Set `ConnectionStrings:PulseStore` to a storage connection string.
- **Auto-creation**: Set `pulse:CreateStorageIfNotExists` to `true` if you want PulseGuard to create missing tables, blobs, and queues on startup (disabled by default outside Development).

**Shared Azure Credential**: Storage (when `PulseStore` is an account name), Data Protection, `WebAppDeployment`, `LogAnalyticsWorkspace`, and Admin Discovery share one credential:
- On **Azure App Service** (`WEBSITE_INSTANCE_ID` set) without `AZURE_CLIENT_SECRET`: `ManagedIdentityCredential` (user-assigned when `AZURE_CLIENT_ID` is set, otherwise system-assigned).
- **Everywhere else**: `DefaultAzureCredential` (environment variables, workload identity, managed identity, developer logins).

### Running Multiple Instances

All instances sharing the same storage account cooperate as one deployment, so **each environment needs its own storage account**:

- At each interval, one instance claims the tick in the `State` table and enqueues one job per pulse check (and agent group) onto the `checkjobs` queue. That instance also runs periodic cleanup.
  - *Clock skew recovery*: An instance whose clock runs ahead can leave a claim in the future, pausing scheduling until that time is reached (logged as a warning). Delete the `schedule` row from the `State` table to recover immediately.
- **Every instance** executes jobs from `checkjobs` up to `SimultaneousPulses` at a time and persists results directly. Interrupted jobs on shutdown are picked up by another instance; failed jobs are not retried until the next interval.
- **Webhooks** are processed by every instance from the shared `webhooks` queue.
- **Live updates (SSE)** poll the `RecentPulses` table while clients are connected, working across instances with a few seconds of lag.
- **Shared sign-in cookies**: Set `DataProtection:BlobUri` and `DataProtection:KeyId` to persist ASP.NET Core Data Protection keys in Blob Storage wrapped with an Azure Key Vault key, so sessions survive scale-out, restarts, and slot swaps.
- **Polling interval**: Configure `pulse:QueuePollingSeconds` (default `10`).

---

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

- **Log export**: Exported from `Warning` up via `Logging:OpenTelemetry:LogLevel` in `appsettings.json` (console logging continues using `Logging:LogLevel`).
- **Resource attributes**: Defaults `service.name` to `pulseguard`, sets `service.version` and `service.instance.id`, runs host/cloud/App Service detectors, and applies `OTEL_SERVICE_NAME` and `OTEL_RESOURCE_ATTRIBUTES` last so they override detected values.

---

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for the full release history.
