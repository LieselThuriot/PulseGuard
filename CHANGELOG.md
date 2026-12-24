# Changelog

All notable changes to PulseGuard are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

> Multi-instance support, identity-based Azure storage, OpenTelemetry/OTLP, API keys, Azure/DevOps discovery, and pulse check sample responses, plus .NET 11 and Angular 22.3.

### Added

- Multi-instance support: instances sharing a storage account run as one deployment. Each interval one instance claims the tick (`State` table) and enqueues one job per check or agent group on the `checkjobs` queue, which every instance works through, up to `SimultaneousPulses` at a time.
- `pulse:QueuePollingSeconds` option, which sets how often instances poll the shared queues.
- Anonymous `/warmup` health endpoint for App Service warmup. It loads the Data Protection key ring and queries Table storage.
- OTLP export. When `OTEL_EXPORTER_OTLP_ENDPOINT` is set, traces, metrics and logs go over OTLP; otherwise Azure Monitor is used when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set. Extra resource attributes come from `OTEL_SERVICE_NAME` and `OTEL_RESOURCE_ATTRIBUTES`. Logs are exported from `Warning` up (`Logging:OpenTelemetry:LogLevel`).
- `PulseGuard` meter covering pulse check duration and state, state changes, alert thresholds, agent check runs, check jobs scheduled and processed, and webhook deliveries.
- API key management: administrators can create, list and revoke API keys (optional expiry, up to 365 days) from a new admin page and the `api/1.0/admin/api-keys` routes. A new `ApiKeys` role guards them.
- API key authentication via the `x-api-key` header, combined with cookie auth in a single `CookieOrApiKey` scheme. Keys are stored as SHA-256 hashes, and validated keys are cached for one minute.
- Identity-based storage access. When a `PulseStore` setting (for example, an environment variable) holds a storage account name, table, blob and queue clients use the app's Azure credential. This takes precedence over the `PulseStore` connection string.
- Shared ASP.NET Core Data Protection keys. When `DataProtection:BlobUri` and `DataProtection:KeyId` are set, keys are stored in that blob and wrapped with that Key Vault key using the app's Azure credential. Sign-in cookies survive scale-out, restarts and slot swaps.
- Health query route returning an aggregated, simplified health view for a list of check IDs.
- `health/query/details` route returning per-check JSON details (group, name, state and last elapsed time) for one or more check IDs.
- `pulses/list` route returning all configured identifiers, sorted by group and name.
- Incident filtering on the overview page, so operators can narrow the view to affected checks.
- Overview heatmap selection syncs to the URL, so a view can be shared and restored.
- Zstandard (`zstd`) response compression, preferred over Brotli and Gzip for clients that support it.
- `MemoryCache` metrics (`Microsoft.Extensions.Caching.Memory.MemoryCache` meter: requests with hit/miss, evictions, entries) in the OpenTelemetry export.
- Collapsible sample-response preview in the Pulse Check admin editor, covering all check types (`HealthApi`, `HealthCheck`, `StatusApi`, `StatusCode`, `Json`, `Contains`). It has Healthy/Failing toggles, copy-to-clipboard, and live `Comparison Value` previews for `Json` and `Contains`.
- Admin discovery endpoints (`api/1.0/admin/discovery/azure/*` and `api/1.0/admin/discovery/devops/*`) and a **Discover / Manual** picker in the Agent Check admin editor. The picker browses Azure subscriptions, Log Analytics workspaces, Workspace `AppRoleName`s, Azure Web Apps, and Azure DevOps organizations (from existing configs and optional `pulse:DevOpsOrganizations`), projects, environments, build definitions, release definitions and stages.

### Changed

- Webhooks are now sent by every instance from the shared `webhooks` queue.
- Live updates (SSE) now poll the `RecentPulses` table while clients are connected, so they work across instances but can lag a few seconds behind.
- Replaced the pulse detail "Since" metric with a "Slowest" metric on the dashboard.
- Replaced the Application Insights SDK with plain OpenTelemetry (ASP.NET Core, HttpClient, Azure SDK, runtime and process instrumentation, App Service and host resource detectors). Health probes are excluded from traces.
- Azure clients (storage, Data Protection, ARM and Log Analytics) share one credential: `ManagedIdentityCredential` on App Service (user-assigned when `AZURE_CLIENT_ID` is set, otherwise system-assigned), `DefaultAzureCredential` elsewhere or when `AZURE_CLIENT_SECRET` is set.
- The OpenAPI document now targets OpenAPI 3.2 (the .NET 11 default), which also describes the event payload of the SSE endpoints.
- Enabled runtime-async (`runtime-async=on`) for the backend.
- Gated OpenAPI/Scalar endpoints to Development and added startup validation for configuration options.
- Admin `PUT` updates now return `204 NoContent` with timeout validation, and admin routes return proper `409 Conflict` and `404 NotFound` responses.
- Replaced `Newtonsoft.Json` in `JsonPulseCheck` with `System.Text.Json`.

### Fixed

- Fixed Views V3 live pulse streaming silently stopping after 1,000 SSE events.
- Fixed Views V3 admin loading states and filtered API Keys badge count, archived-data race conditions when switching pulses, metrics chart resizing when CPU metrics are absent, and overlapping overview load requests.
- Fixed history bar accuracy on the pulse detail view.
- Fixed the Content Security Policy `form-action` directive blocking OpenID Connect form-post sign-in by allowing the configured `Authentication:Authority` origin when authentication is enabled.
- Fixed authentication cookie flags and default settings.
- Fixed a semaphore release-on-cancellation bug and error deserialization in `OAuth2CredentialsService`.
- Fixed undisposed `HttpRequestMessage` and `HttpResponseMessage` instances across pulse checks, agents, OAuth2 token requests, and webhook delivery.
- Fixed unsanitized KQL string interpolation in `LogAnalyticsWorkspaceAgent`, unguarded identifier lookups in pulse/health/event routes, and the cache key typo and pre-midnight archive cache expiry edge case in `ProtoPulseRoutes`.
- Hardened `/warmup` health checks to honor pre-cancelled tokens and return explicit `Unhealthy` results with exception details on failure.
- Fixed pulse check and executor edge cases: rejected whitespace-only bodies consistently across `HealthApi`, `StatusApi`, `HealthCheck`, and `Json` checks; trimmed `HealthCheck` status responses; guarded missing `ComparisonValue` in `ContainsPulseCheck`; skipped malformed header entries without `:`; caught `OperationCanceledException` for timeouts and recorded actual elapsed duration on non-timeout failures.
- Fixed bugs across all five agents: propagated `OperationCanceledException`, rejected non-finite (`NaN`/`Infinity`) metric values, guarded KQL division-by-zero and nullable counter cells in `ApplicationInsightsAgent` and `LogAnalyticsWorkspaceAgent`, replaced crashing `First()` matching with case-insensitive lookup in `LogAnalyticsWorkspaceAgent`, fixed `WebAppDeploymentAgent` Kudu status mapping (`0..4`) and out-of-order window filtering, URI-escaped Azure DevOps URL segments, cached build enrichments in `DevOpsDeploymentAgent`, and computed `DevOpsReleaseAgent` job ranges via `Min`/`Max` timestamps.

### Dependencies

- Upgraded the backend to .NET 11 (`net11.0`).
- Resolved package vulnerabilities by upgrading backend NuGet dependencies and Angular (Views V3) npm packages, and pinned `Microsoft.Bcl.Cryptography` 11.0.1 to replace the vulnerable 10.0.2 pulled in by `Microsoft.IdentityModel.Tokens` (GHSA-jhxf-6qff-p2jg).
- Upgraded Angular (Views V3) through several releases, up to 22.3. Views V3 now requires Node.js 22.22.3+, 24.15+ or 26+ and npm 12.2+.
- Upgraded backend packages, including Azure Storage, ASP.NET Core 11.0.1, FastExpressionCompiler 6, Microsoft.OpenApi 3, OpenTelemetry 1.22, protobuf-net, Scalar 3 and the Roslynator and Visual Studio Threading analyzers.
- Upgraded Views V3 npm packages, including Vitest 5.1, jsdom 31, Bootstrap 5.3.9, d3 and Prettier.

### Removed

- `PulseOptions.Store` option, as storage clients are now registered through dependency injection.
- `Microsoft.ApplicationInsights.AspNetCore`, the authenticated user tracking middleware, and the `APPLICATIONINSIGHTS_DEPENDENCY_TRACKING` / `APPLICATIONINSIGHTS_DISABLE_USER_TRACKING` settings.
- `Newtonsoft.Json` from the backend.

## [views-v3] - 2026-06-26

> Replaces the legacy V1/V2 views with a new Angular single-page frontend, complete with an overview dashboard, D3 charts, heatmaps, live pulse streaming, theming, and a componentized admin, all on Angular 22.

### Added

- Angular single-page application (Views V3) covering dashboard, pulse detail, admin, and auth flows. It replaces the legacy static views.
- Overview page with a live refresh indicator, compact display mode, and time-ago rendering for quick status across pulses.
- D3.js response chart next to the metrics chart, with configurable decimation and percentile controls and extended overlay rendering.
- Interactive heatmaps with hover tooltips and a shared uptime utility for viewing pulse history over time, with new backend heatmap data support.
- History timeline bar, a subtle status-badge variant, and badge tooltips on the log overview.
- Matrix and Synthwave visual themes, selectable from the navbar via a theme service.
- Automatic version check that detects a new frontend build and prompts the user to reload, with graceful chunk-load error handling.
- Admin area split into agent, pulse, webhook, credential, and user list/editor components, plus reusable header-editor and string-list-editor controls.
- Jest test suite across components, services, guards, interceptors, and chart logic.

### Changed

- Refactored large dashboard components into smaller units, extracting shared chart rendering, utility, and styling modules.
- Improved mobile responsiveness for the health bar, controls, navbar, and dashboard layouts.
- Standardized admin editor layouts and credential selection, renamed the webhook `isEnabled` field to `enabled`, and improved editor back-navigation and routing.
- Improved accessibility and performance across dashboard components, and refined tree selection color, default decimation, and percentile settings.
- Optimized scrollbar styling and embedded self-hosted Nunito, Oxanium, and Share Tech Mono fonts.
- Adopted Angular `@let` bindings for signals reused within templates.

### Fixed

- Fixed pulse, agent, and webhook creation bugs and corrected loading of the agent editor and its credentials.
- Fixed agent header validation across DevOps deployment/release and Web App deployment agents and corrected the agent label.
- Fixed chart zooming, margins, forecast data loading, graph re-rendering on decimation/percentile changes, and assorted chart and input-field rendering issues.
- Fixed navbar rendering in the Matrix theme and stopped the pulse graph from growing awkwardly.

### Removed

- Obsolete Views V1 and Views V2 projects, their assets, and their backend routes.
- Redundant startup migration from the backend.

### Security

- Rejected unknown users at authentication when user upserting is disabled.

### Performance

- Optimized HTTP cache headers on backend routes.
- Resolved the last fresh blob at startup instead of downloading the full archive.

### Dependencies

- Upgraded the frontend to Angular 22 and the .NET SDK version.
- Migrated protobuf handling from `protobufjs` to `@protobuf-ts/runtime`.
- Upgraded .NET (`Directory.Packages.props`) and npm packages across several rounds.

## [credentialmanagement] - 2026-03-06

> Credential management with OAuth2, API key, and basic auth types, encrypted secret storage, and an admin credential editor.

### Added

- Reusable client credential management. Pulse checks, agent checks, and webhooks can authenticate to protected endpoints with shared credentials configured in a new admin credential editor.
- Credential types for OAuth2 client credentials, API key, and basic auth, via a new `CredentialType` model and credential entities.
- Archived results merged into the API, so historical and live pulse data come back together.

### Security

- Encrypted stored credential secrets at rest with `EncryptionService`, instead of keeping them in plain text.

### Changed

- Consolidated credential handling behind a shared `IHaveCredentials` abstraction across pulses, agents, and webhooks.
- Renamed `TokenService` to `OAuth2CredentialsService` and reworked credential settings for the new credential-type model.
- Rewrote the Azure DevOps release agent.
- Excluded internal auth token requests from pulse and agent timing, so latency metrics only reflect the monitored endpoints.

### Performance

- Enabled HTTP response compression on the API.
- Precompiled the Protobuf serializers for pulse and agent check result entities.
- Removed a redundant duplicate GET operation in the proto pulse routes.

### Fixed

- Fixed lock release in `AuthService` so the lock is always released.
- Fixed an incorrect admin icon in the Views frontend.

### Dependencies

- Upgraded Application Insights telemetry to version 3.0.
- Updated NuGet packages across the solution.

## [fluent] - 2026-01-20

> Moves Azure Table Storage persistence to the Fluent Tables library and switches the solution to .slnx.

### Changed

- Reworked Azure Table Storage persistence to use Fluent Tables, updating all table entities (`PulseContext`, `PulseCounter`, `UniqueIdentifier`, `User`), the pulse store, auth setup, app startup, and the event/admin/pulse/badge/health/proto route handlers.
- Raised the default alert threshold to 5 across the pulse options and pulse store.
- Migrated the solution from the legacy `.sln` format to the XML-based `.slnx` format.

### Dependencies

- Upgraded backend NuGet packages, including the Table Storage dependencies pulled in by the Fluent Tables migration, and refreshed the Views and Views.V2 frontend project package references.

## [sse] - 2025-12-05

> Swaps the WebSocket live-event transport for Server-Sent Events and adds a Content Security Policy to API responses.

### Changed

- Replaced the WebSocket-based live event channel with Server-Sent Events (SSE), reworking `EventRoutes` and switching the frontend client from `index.ws.js` to `index.sse.js`.
- Filtered the SSE initial-state payload so clients receive only the relevant events when a stream connects.
- Refactored the minimal-API route registrations (Admin, Badge, Event, Health, ProtoPulse, Pulse) and the serializer context to the new extension-method syntax.

### Security

- Added a Content Security Policy (CSP) response header to the API routes.

### Removed

- `WebSocketRoutes` handler and its server-side wiring, now that SSE replaces it.

### Dependencies

- Updated NuGet package references in `Directory.Packages.props` as part of the SSE migration.

## [source-gen-logging] - 2025-11-23

> Switches all logging to compile-time source-generated log methods.

### Changed

- Converted logging throughout the service to source-generated `LoggerMessage` methods, split into per-subsystem partial classes (`PulseEvents.Agents`, `.Checks`, `.HostedServices`, `.Routes`, `.Store`, `.Webhooks`).
- Replaced the hand-maintained `PulseEventIds` constants with source-generated `PulseEvents` definitions and updated the call sites to match.

### Performance

- Generated log methods at compile time, so hot logging paths no longer pay for runtime message formatting or boxing.

## [threshold-webhooks] - 2025-11-23

> Threshold-breach webhook alerts and strongly-typed, polymorphic webhook events, with the backend moved to .NET 10.

### Added

- Threshold-breach alerting that fires webhooks when pulse counters cross configured alert thresholds, using a new `PulseCounter` entity and threshold options.
- A webhook editor view in the admin UI. Admin editors now show which item is being edited.

### Changed

- Reworked webhook events into strongly-typed, polymorphic payloads with explicit event types, and simplified the webhook hosted service and dispatch logic.
- Reworked the webhook admin models and routes (creation, update, and entry requests) to match the new typed webhook events.

### Fixed

- Made webhook processing fail silently on deserialization errors and log the offending request bodies for diagnosis.
- Fixed eager blob archiving so archiving no longer runs prematurely.
- Fixed pulse counting logic across the pulse store and related routes.
- Prevented an unwanted redirect on WebSocket connections in the frontend live-event stream.

### Removed

- `MagicConstants` source-generator project and its associated build tooling.

### Dependencies

- Upgraded the backend to .NET 10 and consolidated package references accordingly.

## [deployments] - 2025-11-23

> Deployment-monitoring agents for Azure Web App and Azure DevOps, with heatmap deployment markers.

### Added

- An Azure DevOps Deployment agent that tracks deployment activity, using a new `DeploymentResult` entity and agent check type.
- A DevOps Release agent for monitoring Azure DevOps release pipelines.
- An Azure Web App Deployment agent for tracking web app deployments.
- A build ID filter for the DevOps Deployment agent, so shared environments can be scoped to specific builds, plus guidance on the required PAT token.
- Deployments show on the heatmap as white dots with hover tooltips. Near-instant deployments render as one consolidated deploy line.
- The admin agent editor can create and configure the new deployment and release agent types.

### Changed

- Narrowed the check windows used by the DevOps and Web App deployment agents.

### Fixed

- Handled ongoing deployments whose end time is still null so in-progress deployments report correctly.

### Performance

- Optimized the DevOps Deployment agent's data collection and configuration handling.

### Dependencies

- Added and updated NuGet package references in `Directory.Packages.props` for the new deployment agents.

## [admin-responses] - 2025-11-07

### Changed

- Reworked admin routes (agent, pulse, user, and webhook editors) to return HTTP conflict responses when concurrent modifications are detected, and updated the editor UIs to handle the new conflict states.

## [forecasting] - 2025-10-30

> Client-side forecasting for pulse trends in the V2 frontend, plus script and error-handling cleanup.

### Added

- A forecasting feature for the V2 dashboard. A forecasting engine (`index.forecast.js`) is wired into the detail view to project pulse trends.
- The missing Popper dependency in the admin editors (agent, pulse, user, webhook) and the main index, so tooltips and dropdowns position correctly.

### Changed

- Consolidated script includes across the admin editors and main index page.

### Fixed

- Suppressed spurious error display when in-flight requests are aborted in the detail view.
- Corrected a boolean check in the backend request handling (`Program.cs`).

## [admin] - 2025-10-27

> A web-based admin console for managing pulse checks, agents, webhooks, and users, with admin API routes and authentication.

### Added

- Administration screens and backing admin API routes for creating, updating, and deleting pulse checks and agent checks from the UI.
- Webhook management, letting operators configure webhook endpoints and their trigger conditions through editor screens.
- User management with create, update, rename, and delete support, including optional roles per user.
- User display names and a last-visited timestamp in the admin user list.
- The admin console uses tabs to separate pulses, agents, webhooks, and users.
- Sortable admin listings.
- Diagnostic logging across the admin routes.
- An expanded README covering setup and usage.

### Changed

- Split the admin frontend's monolithic scripts into per-entity editor modules (pulse, agent, webhook, user) with shared common logic, cutting overall code size.
- Consolidated the editor action buttons and user-management logic into shared, reusable components.

### Fixed

- Fixed a blob-handling issue in the pulse store persistence layer.
- Added a null check when resolving users during authentication setup.

### Security

- Added an authenticated admin login flow with redirects gating access to the administration console.

### Dependencies

- Upgraded backend NuGet package dependencies.

## [agents] - 2025-08-28

> Agent Checks for resource and performance metrics from Application Insights and Log Analytics Workspace, with CPU, memory, and IO graphs.

### Added

- Agent Checks, a new monitoring type that collects resource and performance metrics next to pulse checks. It uses new agent configuration, check-result entities, and blob-backed storage.
- An Application Insights agent for querying application resource and performance metrics.
- A Log Analytics Workspace agent for querying resource and performance metrics via Kusto.
- Agent metric views on the dashboard details screen, with CPU and memory graphs and IO tracking in its own color.
- Bulk agent execution, so a single agent can serve multiple services that share a location and avoid redundant queries.

### Changed

- Reworked `UniqueIdentifier` handling to drive consistent store name generation across routes, WebSocket/event streaming, and the pulse store.
- Switched pulse store writes to replace-on-update semantics.
- Standardized blob timestamp storage and serialization for agent and pulse check results.

### Fixed

- Corrected metric timestamp mapping so CPU, memory, and IO graphs render gaps accurately and line up data points correctly.
- Fixed the Log Analytics Workspace query to filter on time before the app role name and to use the query time range correctly.
- Stopped projecting the timestamp for Application Insights queries to avoid incorrect metric mapping.
- Fixed a null reference in the pulse hosted background service.

### Dependencies

- Added the Azure Monitor / Log Analytics query package required by the new Log Analytics Workspace agent.

## [live-events] - 2025-08-13

> Live event streaming over Server-Sent Events and WebSockets, with health badges and date-range presets in the V2 frontend.

### Added

- A live event stream backend that exposes real-time pulse updates through new event routes and a `PulseEventService`, with supporting event models and serializer context.
- WebSocket support through a new `WebSocketRoutes` endpoint, plus a V2 frontend live view that streams pulse state as it changes.
- More WebSocket entry points, so live updates can be consumed from additional views and contexts.
- Health badges on the V2 dashboard, colored by status severity.
- Prefilled date ranges on the V2 detail and overview views for quicker time-window selection.

### Changed

- Live-view connection errors now show a toast and dismiss the offcanvas panel.

### Fixed

- Fixed WebSocket group names containing dots, which some reverse proxies rejected.
- Fixed WebSocket inputs so they are URI-component encoded before use.

### Dependencies

- Upgraded NuGet package dependencies in `Directory.Packages.props`.

## [proto] - 2025-06-23

> End-to-end Protobuf pulse responses, with a decoupled Table Storage layer and streaming async results.

### Added

- Protobuf-encoded pulse responses through proto pulse routes and a shared `ProtoResult` type, with client-side Protobuf decoding in the Views V2 dashboard.
- Streaming pulse retrieval with `IAsyncEnumerable` across the async pulse store and webhook services.

### Changed

- Decoupled Azure Table Storage into its own layer, which simplifies pulse route and entity persistence wiring.
- Slimmed down pulse and webhook models (`PulseEvent`, `PulseOverview`, `PulseReport`, `WebhookEvent`) and their serialization for the new Protobuf pipeline.

### Security

- Added authentication setup (`AuthSetup`) applied to the pulse routes.

### Dependencies

- Adopted Microsoft's `System.Linq.AsyncEnumerable` library for asynchronous streaming.
- Realigned Table Storage and related package references in `Directory.Packages.props`.

## [heatmaps-canvas] - 2025-06-16

> Re-implements the V2 dashboard heatmap on an HTML canvas, with fixes for large datasets, tooltips, and UTC dates.

### Added

- Pulse history heatmap redrawn with HTML canvas in the V2 Views dashboard, replacing the earlier DOM-based approach.
- Loading spinner while heatmap data is fetched and drawn.

### Fixed

- Fixed a crash when computing min/max values over very large history arrays.
- Fixed UTC date handling in the canvas heatmap so timestamps render correctly.
- Fixed heatmap tooltip positioning when the view is scrolled.

### Performance

- Optimized min/max computation in the heatmap details rendering.

### Dependencies

- Upgraded backend NuGet packages via `Directory.Packages.props`.

## [heatmaps] - 2025-06-03

> Heatmap visualizations for the V2 detail view, with layout refinements.

### Added

- Heatmap visualizations in the V2 pulse detail view, showing health history over time through a larger detail renderer and supporting styles.

### Changed

- Reworked the heatmap rendering and styling.
- Set the V2 header page title to include the maintainer's name.

### Fixed

- Fixed the filter dropdown position in the V2 overview.

## [views-v2] - 2025-05-20

> Offcanvas panels in the V2 frontend, plus tidied NuGet package management.

### Added

- Offcanvas slide-out panels in the V2 Views frontend. The index page layout and detail rendering now show pulse details in its own panel.

### Changed

- Restructured the V2 index HTML and details/index JavaScript around the offcanvas detail view, with stylesheet adjustments.

### Dependencies

- Reworked central NuGet package management in `Directory.Packages.props` and pruned `Directory.Build.props`.
- Added a `nuget.config` to pin package sources.

## [auth] - 2025-05-10

> Optional OIDC authentication and reverse-proxy-aware request handling, along with detail-view charts and linking.

### Added

- Optional OIDC authentication with cookie-based sessions, protecting badge, health, and pulse routes when enabled.
- Per-user telemetry capture on authorized requests.
- Chart overlays, multi-chart rendering improvements, and groundwork for multiple charts on the detail view.
- Deep-linking through extra URL parameters, and the ability to center a specific bucket on the timeline.
- Toast notification when primary detail-view data fails to load.

### Changed

- Promoted the new Views (v-next) project to the default frontend, replacing the previous default routing.
- Forwarded-headers handling now runs first and only when authorized, with known networks and proxies cleared so PulseGuard works behind a reverse proxy.
- Set explicit authentication cookie options and disabled view caching that interfered with OIDC.
- Improved background hosted services (pulse store, webhooks, pulse execution) and refactored pulse check result handling.
- Cache-busting timestamps on static file references, with tuned view caching.

### Fixed

- Stopped logging pulse store append failures as errors.
- Updated frontend fetch paths after the view routing swap.

## [timedout] - 2025-04-16

> Separate TimedOut pulse state and an asynchronous storage pipeline, plus overview health filtering and logging improvements.

### Added

- A distinct `TimedOut` pulse state, shown separately from Unhealthy, with its own clock icon, badge color, and state styling.
- Health filter on the overview screen to narrow pulses by health status. Groups expand and collapse as the filter changes.
- Asynchronous pulse storage pipeline (`AsyncPulseStoreService`, a hosted background service, and Protobuf serialization) that queues report and webhook-event persistence.
- Volatility indicator on the pulse details view.
- Time fields on the pulse details and overview views.

### Changed

- New overview color schemes and icons, and state history now lists the newest state first.
- Status badges, Bootstrap icons, and toast colors in the log view have been updated.
- Health contract logging parses enums more defensively, and `SocketException`s are logged on their own path.
- Queue messages use their creation time, and logging event IDs in the async store service are corrected.

### Fixed

- Fixed missing measurements not rendering on the details graph.
- Fixed tooltip parsing (`title` vs. `data-bs-title`) and improved tooltip alignment and wrapping in the log view.
- Fixed a boolean check in the `HealthCheck` pulse check.

### Dependencies

- Upgraded packages in `Directory.Packages.props`, so Table Storage downloads data with parallel requests.

## [archive] - 2025-04-04

> Protobuf archival of older pulse check results into consolidated Block Blobs, plus percentile stats and quick range filtering.

### Added

- Protobuf-based archival of pulse check results, with an `ArchivedPulseCheckResult` entity and a blob serializer that stores archived data compactly.
- Older pulse check results merged into a single Block Blob.
- Percentile statistics on the pulse detail view.
- Quick range filtering on the pulse detail view.

### Changed

- Reworked V2 frontend theming and iconography across the index and detail views.
- Pulse states are serialized with invariant culture.
- Pulses are indented rather than their names in the index view.
- View routes are excluded from the Scalar API documentation.

### Fixed

- Fixed the partition key used for `PulseCheckResult` entities.
- Stopped the badge and log button from wrapping in the detail view.

### Dependencies

- Added Protobuf serialization package support for the new archival pipeline.

## [dashboard] - 2025-03-28

> A new V2 dashboard frontend with interactive response-time charts, a log view, and time-range pickers, plus two weeks of AppendBlob history and faster serialization.

### Added

- New `PulseGuard.Views.V2` frontend, split off from the experimental v-next views into its own project and wired up via its own route.
- Interactive response-time and state charts on the pulse detail view, with zoom, ctrl-based panning, and configurable zoom limits.
- From/to date-range picker for scoping the detail charts to any time window.
- Log canvas view that renders per-pulse history and fills in missing data entries for gaps.
- AppendBlob persistence of the last two weeks of response times and states, with `Pulse`, `PulseCheckResult`, `PulseConfiguration`, and `Webhook` entities.
- Loading spinner and a start-time display on the detail view.
- API documentation exposed through OpenAPI and Scalar.
- New application icons and favicon.

### Changed

- Layout and sizing reworked for mobile, including offcanvas width, pulse entry heights, scroll bars, and full-screen fill.
- Request timeouts are persisted as their actual duration instead of 0.
- Extra bucket on state changes, so transitions render more accurately in charts.

### Fixed

- Fixed chart overflow and graph rendering when checks respond slowly.
- Displayed `0%` instead of `NaN` when a metric could not be computed.
- Handled fetch aborts cleanly when requests are cancelled.
- Restricted tooltip hiding to large screens only.
- Fixed blob appending logic.

### Performance

- Blob deserialization uses Span-based parsing instead of splitting strings, plus broader serialization improvements.
- Pulses are filtered by Id before download, which supports partition/row-key logic that tags can't express and reduces data pulled.
- Iterate pulses only once when processing state changes.
- Chart data decimation keeps large time-series responsive.

### Dependencies

- Bumped centrally managed package versions in `Directory.Packages.props` and added OpenAPI/Scalar packages.

## [core] - 2025-03-05

> Initial release of the PulseGuard health-monitoring service, with synthetic pulse checks, webhook delivery, Azure Table Storage persistence, and a first web frontend.

### Added

- Core pulse-check engine with a pluggable `PulseCheckFactory`, supporting `HealthApi`, `StatusCode`, `Json`, `Contains`, and `HealthCheck` endpoint checks.
- `StatusApi` pulse check type for probing status-endpoint responses, with a `StatusApiResponse` model and serializer support.
- Hosted background services that run pulse checks (`PulseHostedService`) and dispatch queued webhooks (`WebhookHostedService`).
- Webhook delivery through `WebhookService`, with a `WebhookEvent` model for notifying external consumers of pulse results.
- Minimal-API routes for pulse data, health, and status badges (`PulseRoutes`, `HealthRoutes`, `BadgeRoutes`).
- Pulse state and reports persisted to Azure Table Storage through `PulseContext` and `PulseStore`.
- Views frontend project with a dashboard index page, per-check detail views, single and group chart pages, and supporting icons and assets.
- MagicConstants source generator project, which generates constants at build time.
- ARM deployment templates for Application Insights, hosting profile, and storage provisioning.

### Changed

- Added HTTP response headers, enabled static-asset minification, and updated the MagicConstants generator.
- Route registration consolidated into a shared Routes definition, and Program startup simplified.

### Performance

- A duplicated copy of recent pulse records is kept to speed up reads of recent history.

### Dependencies

- Upgraded NuGet packages and build configuration across multiple passes, including MagicConstants and Views project tooling.

[Unreleased]: https://github.com/LieselThuriot/PulseGuard/compare/views-v3...HEAD
[views-v3]: https://github.com/LieselThuriot/PulseGuard/compare/credentialmanagement...views-v3
[credentialmanagement]: https://github.com/LieselThuriot/PulseGuard/compare/fluent...credentialmanagement
[fluent]: https://github.com/LieselThuriot/PulseGuard/compare/sse...fluent
[sse]: https://github.com/LieselThuriot/PulseGuard/compare/source-gen-logging...sse
[source-gen-logging]: https://github.com/LieselThuriot/PulseGuard/compare/threshold-webhooks...source-gen-logging
[threshold-webhooks]: https://github.com/LieselThuriot/PulseGuard/compare/deployments...threshold-webhooks
[deployments]: https://github.com/LieselThuriot/PulseGuard/compare/admin-responses...deployments
[admin-responses]: https://github.com/LieselThuriot/PulseGuard/compare/forecasting...admin-responses
[forecasting]: https://github.com/LieselThuriot/PulseGuard/compare/admin...forecasting
[admin]: https://github.com/LieselThuriot/PulseGuard/compare/agents...admin
[agents]: https://github.com/LieselThuriot/PulseGuard/compare/live-events...agents
[live-events]: https://github.com/LieselThuriot/PulseGuard/compare/proto...live-events
[proto]: https://github.com/LieselThuriot/PulseGuard/compare/heatmaps-canvas...proto
[heatmaps-canvas]: https://github.com/LieselThuriot/PulseGuard/compare/heatmaps...heatmaps-canvas
[heatmaps]: https://github.com/LieselThuriot/PulseGuard/compare/views-v2...heatmaps
[views-v2]: https://github.com/LieselThuriot/PulseGuard/compare/auth...views-v2
[auth]: https://github.com/LieselThuriot/PulseGuard/compare/timedout...auth
[timedout]: https://github.com/LieselThuriot/PulseGuard/compare/archive...timedout
[archive]: https://github.com/LieselThuriot/PulseGuard/compare/dashboard...archive
[dashboard]: https://github.com/LieselThuriot/PulseGuard/compare/core...dashboard
[core]: https://github.com/LieselThuriot/PulseGuard/commits/core
