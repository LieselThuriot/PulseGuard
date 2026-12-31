using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Infrastructure;
using PulseGuard.Models.Admin;
using PulseGuard.Services;
using System.Net;
using System.Net.Http.Json;
using System.Net.Mime;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AdminRoutesExtendedIntegrationTests(AzuriteFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Program>? _factory;

    public ValueTask InitializeAsync()
    {
        _factory = fixture.CreateWebApplicationFactory(builder =>
        {
            builder.UseSetting("Authentication:Authority", "https://issuer.example.test");
            builder.UseSetting("Authentication:Id", "test-client-id");
            builder.UseSetting("Authentication:Secret", "test-client-secret");

            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                        {
                            options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                            options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                            options.DefaultScheme = TestAuthHandler.SchemeName;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            });
        });

        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task PulseConfigurationRoutes_CreateGetToggleUpdateAndDelete()
    {
        using HttpClient client = _factory!.CreateClient();
        string suffix = Guid.NewGuid().ToString("N");
        string group = $"PulseCrud-{suffix}";
        string name = $"Site-{suffix}";

        PulseCreationRequest request = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = group,
            Name = name,
            Location = "https://example.test/site",
            Timeout = 10,
            DegrationTimeout = 5,
            Enabled = true
        };

        using HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/1.0/admin/configurations/pulse", request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        PulseEntry entry = await FindOverviewEntryAsync(client, group, name);
        string sqid = entry.Id;
        Assert.True(entry.Enabled);

        PulseCreationRequest? fetched = await client.GetFromJsonAsync<PulseCreationRequest>($"/api/1.0/admin/configurations/pulse/{sqid}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(fetched);
        Assert.Equal(group, fetched.Group);
        Assert.Equal(name, fetched.Name);
        Assert.Equal("https://example.test/site", fetched.Location);

        using HttpResponseMessage disableResponse = await client.PutAsync($"/api/1.0/admin/configurations/pulse/{sqid}/false", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, disableResponse.StatusCode);
        Assert.False((await FindOverviewEntryAsync(client, group, name)).Enabled);

        using HttpResponseMessage missingToggle = await client.PutAsync($"/api/1.0/admin/configurations/pulse/missing-{suffix}/true", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missingToggle.StatusCode);

        PulseCreationRequest updated = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = group,
            Name = name,
            Location = "https://example.test/site-v2",
            Timeout = 20,
            DegrationTimeout = 15,
            Enabled = false
        };

        using HttpResponseMessage updateResponse = await client.PutAsJsonAsync($"/api/1.0/admin/configurations/pulse/{sqid}", updated, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, updateResponse.StatusCode);

        PulseCreationRequest? refetched = await client.GetFromJsonAsync<PulseCreationRequest>($"/api/1.0/admin/configurations/pulse/{sqid}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(refetched);
        Assert.Equal("https://example.test/site-v2", refetched.Location);
        Assert.Equal(20, refetched.Timeout);

        PulseCreationRequest invalidContains = new()
        {
            Type = PulseCheckType.Contains,
            Group = group,
            Name = name,
            Location = "https://example.test/site",
            Timeout = 10,
            DegrationTimeout = 5,
            ComparisonValue = null
        };

        using HttpResponseMessage invalidUpdate = await client.PutAsJsonAsync($"/api/1.0/admin/configurations/pulse/{sqid}", invalidContains, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, invalidUpdate.StatusCode);

        using HttpResponseMessage getMissing = await client.GetAsync($"/api/1.0/admin/configurations/pulse/missing-{suffix}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, getMissing.StatusCode);

        using HttpResponseMessage deleteResponse = await client.DeleteAsync($"/api/1.0/admin/configurations/pulse/{sqid}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        using HttpResponseMessage getDeleted = await client.GetAsync($"/api/1.0/admin/configurations/pulse/{sqid}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, getDeleted.StatusCode);

        using HttpResponseMessage deleteAgain = await client.DeleteAsync($"/api/1.0/admin/configurations/pulse/{sqid}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);
    }

    [Fact]
    public async Task AdminOverviewRoutes_ReturnsPulseAndAgentEntries_AndRenamesThem()
    {
        using HttpClient client = _factory!.CreateClient();
        string suffix = Guid.NewGuid().ToString("N");
        string group = $"Overview-{suffix}";
        string name = $"Api-{suffix}";

        PulseCreationRequest request = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = group,
            Name = name,
            Location = "https://example.test/api",
            Timeout = 10,
            DegrationTimeout = 5
        };

        using HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/1.0/admin/configurations/pulse", request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        string sqid = (await FindOverviewEntryAsync(client, group, name)).Id;

        PulseAgentCreationRequest agentRequest = new()
        {
            Location = "https://ai.example.test/metrics",
            ApplicationName = $"app-{suffix}"
        };

        using HttpResponseMessage agentResponse = await client.PostAsJsonAsync($"/api/1.0/admin/configurations/agent/{sqid}/ApplicationInsights", agentRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, agentResponse.StatusCode);

        using HttpResponseMessage overview = await client.GetAsync("/api/1.0/admin/configurations", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, overview.StatusCode);
        Assert.Equal(MediaTypeNames.Application.Json, overview.Content.Headers.ContentType?.MediaType);

        List<PulseEntry> entries = await overview.Content.ReadFromJsonAsync<List<PulseEntry>>(s_json, cancellationToken: TestContext.Current.CancellationToken) ?? [];
        Assert.Contains(entries, e => e.Id == sqid && e.Type == PulseEntryType.Normal && e.SubType == PulseCheckType.StatusCode.Stringify() && e.Group == group && e.Name == name);
        Assert.Contains(entries, e => e.Id == sqid && e.Type == PulseEntryType.Agent && e.SubType == "ApplicationInsights" && e.Group == group && e.Name == name);

        string renamedGroup = $"Renamed-{suffix}";
        string renamedName = $"Renamed-Api-{suffix}";
        using HttpResponseMessage renameResponse = await client.PutAsJsonAsync($"/api/1.0/admin/configurations/{sqid}/name", new PulseUpdateRequest(renamedGroup, renamedName), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, renameResponse.StatusCode);

        List<PulseEntry> renamed = await client.GetFromJsonAsync<List<PulseEntry>>("/api/1.0/admin/configurations", s_json, cancellationToken: TestContext.Current.CancellationToken) ?? [];
        List<PulseEntry> forSqid = [.. renamed.Where(e => e.Id == sqid)];
        Assert.Equal(2, forSqid.Count);
        Assert.All(forSqid, e =>
        {
            Assert.Equal(renamedGroup, e.Group);
            Assert.Equal(renamedName, e.Name);
        });
    }

    [Fact]
    public async Task AgentConfigurationRoutes_CreateValidateGetUpdateToggleAndDelete()
    {
        using HttpClient client = _factory!.CreateClient();
        string sqid = AzuriteFixture.UniqueId("agent");
        string missingSqid = AzuriteFixture.UniqueId("missing-agent");
        const string type = "ApplicationInsights";

        PulseAgentCreationRequest request = new()
        {
            Location = "https://ai.example.test/metrics",
            ApplicationName = "orders-api"
        };

        using HttpResponseMessage createResponse = await client.PostAsJsonAsync($"/api/1.0/admin/configurations/agent/{sqid}/{type}", request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using HttpResponseMessage duplicateResponse = await client.PostAsJsonAsync($"/api/1.0/admin/configurations/agent/{sqid}/{type}", request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        PulseAgentCreationRequest invalid = new()
        {
            Location = "https://devops.example.test",
            ApplicationName = "orders-api"
        };

        using HttpResponseMessage invalidResponse = await client.PostAsJsonAsync($"/api/1.0/admin/configurations/agent/{AzuriteFixture.UniqueId("invalid-agent")}/WebAppDeployment", invalid, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        PulseAgentCreationRequest? fetched = await client.GetFromJsonAsync<PulseAgentCreationRequest>($"/api/1.0/admin/configurations/agent/{sqid}/{type}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(fetched);
        Assert.Equal("orders-api", fetched.ApplicationName);
        Assert.Equal("https://ai.example.test/metrics", fetched.Location);
        Assert.True(fetched.Enabled);

        using HttpResponseMessage getMissingType = await client.GetAsync($"/api/1.0/admin/configurations/agent/{sqid}/WebAppDeployment", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, getMissingType.StatusCode);

        using HttpResponseMessage disableResponse = await client.PutAsync($"/api/1.0/admin/configurations/agent/{sqid}/{type}/false", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, disableResponse.StatusCode);

        PulseAgentCreationRequest? disabled = await client.GetFromJsonAsync<PulseAgentCreationRequest>($"/api/1.0/admin/configurations/agent/{sqid}/{type}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(disabled);
        Assert.False(disabled.Enabled);

        using HttpResponseMessage toggleMissing = await client.PutAsync($"/api/1.0/admin/configurations/agent/{missingSqid}/{type}/true", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, toggleMissing.StatusCode);

        PulseAgentCreationRequest update = new()
        {
            Location = "https://ai.example.test/metrics-v2",
            ApplicationName = "orders-api-v2",
            Enabled = false
        };

        using HttpResponseMessage updateResponse = await client.PutAsJsonAsync($"/api/1.0/admin/configurations/agent/{sqid}/{type}", update, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, updateResponse.StatusCode);

        PulseAgentCreationRequest? updated = await client.GetFromJsonAsync<PulseAgentCreationRequest>($"/api/1.0/admin/configurations/agent/{sqid}/{type}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(updated);
        Assert.Equal("orders-api-v2", updated.ApplicationName);

        using HttpResponseMessage updateMissing = await client.PutAsJsonAsync($"/api/1.0/admin/configurations/agent/{missingSqid}/{type}", update, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, updateMissing.StatusCode);

        using HttpResponseMessage deleteResponse = await client.DeleteAsync($"/api/1.0/admin/configurations/agent/{sqid}/{type}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        using HttpResponseMessage getDeleted = await client.GetAsync($"/api/1.0/admin/configurations/agent/{sqid}/{type}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, getDeleted.StatusCode);

        using HttpResponseMessage deleteAgain = await client.DeleteAsync($"/api/1.0/admin/configurations/agent/{sqid}/{type}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);
    }

    [Fact]
    public async Task ApiKeyRoutes_CreateListValidateAndRevoke()
    {
        using HttpClient client = _factory!.CreateClient();
        string label = AzuriteFixture.UniqueId("ci-key");

        using HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/1.0/admin/api-keys", new ApiKeyCreationRequest(label, 30), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);

        ApiKeyCreatedResponse? created = await createResponse.Content.ReadFromJsonAsync<ApiKeyCreatedResponse>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(created);
        Assert.StartsWith(ApiKeyService.KeyPrefix, created.Key, StringComparison.Ordinal);

        using HttpResponseMessage listResponse = await client.GetAsync("/api/1.0/admin/api-keys", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        string listBody = await listResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(created.Key, listBody, StringComparison.Ordinal);

        List<ApiKeyEntry> entries = await listResponse.Content.ReadFromJsonAsync<List<ApiKeyEntry>>(cancellationToken: TestContext.Current.CancellationToken) ?? [];
        ApiKeyEntry entry = Assert.Single(entries, e => e.Id == created.Id);
        Assert.Equal(label, entry.Label);
        Assert.Equal(30, entry.ValidForDays);

        using HttpResponseMessage blankLabel = await client.PostAsJsonAsync("/api/1.0/admin/api-keys", new ApiKeyCreationRequest("   ", null), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, blankLabel.StatusCode);

        using HttpResponseMessage tooLong = await client.PostAsJsonAsync("/api/1.0/admin/api-keys", new ApiKeyCreationRequest(new string('x', 101), null), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        using HttpResponseMessage zeroDays = await client.PostAsJsonAsync("/api/1.0/admin/api-keys", new ApiKeyCreationRequest(AzuriteFixture.UniqueId("zero"), 0), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, zeroDays.StatusCode);

        using HttpResponseMessage tooManyDays = await client.PostAsJsonAsync("/api/1.0/admin/api-keys", new ApiKeyCreationRequest(AzuriteFixture.UniqueId("long"), 366), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, tooManyDays.StatusCode);

        using HttpResponseMessage revokeResponse = await client.DeleteAsync($"/api/1.0/admin/api-keys/{created.Id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, revokeResponse.StatusCode);

        using HttpResponseMessage revokeAgain = await client.DeleteAsync($"/api/1.0/admin/api-keys/{created.Id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, revokeAgain.StatusCode);

        List<ApiKeyEntry> afterRevoke = await client.GetFromJsonAsync<List<ApiKeyEntry>>("/api/1.0/admin/api-keys", cancellationToken: TestContext.Current.CancellationToken) ?? [];
        Assert.DoesNotContain(afterRevoke, e => e.Id == created.Id);
    }

    [Fact]
    public async Task CredentialRoutes_ApiKeyAndOAuth2_CreateConflictUpdateListAndDelete()
    {
        using HttpClient client = _factory!.CreateClient();
        string apiKeyId = AzuriteFixture.UniqueId("apikey-cred");
        string oauthId = AzuriteFixture.UniqueId("oauth-cred");
        string missingId = AzuriteFixture.UniqueId("missing-cred");

        ApiKeyCredentialRequest apiKeyRequest = new("X-Api-Key", "secret-1");
        using HttpResponseMessage apiKeyCreate = await client.PostAsJsonAsync($"/api/1.0/admin/credentials/apikey/{apiKeyId}", apiKeyRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, apiKeyCreate.StatusCode);

        using HttpResponseMessage apiKeyDuplicate = await client.PostAsJsonAsync($"/api/1.0/admin/credentials/apikey/{apiKeyId}", apiKeyRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, apiKeyDuplicate.StatusCode);

        using HttpResponseMessage apiKeyUpdateMissing = await client.PutAsJsonAsync($"/api/1.0/admin/credentials/apikey/{missingId}", new ApiKeyCredentialRequest("X-Other", "secret-2"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, apiKeyUpdateMissing.StatusCode);

        using HttpResponseMessage apiKeyUpdate = await client.PutAsJsonAsync($"/api/1.0/admin/credentials/apikey/{apiKeyId}", new ApiKeyCredentialRequest("X-Other", "rotated-secret"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, apiKeyUpdate.StatusCode);

        OAuth2CredentialRequest oauthRequest = new("https://idp.example.test/oauth2/token", "pulse-client", "client-secret", "api.read");
        using HttpResponseMessage oauthCreate = await client.PostAsJsonAsync($"/api/1.0/admin/credentials/oauth2/{oauthId}", oauthRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, oauthCreate.StatusCode);

        using HttpResponseMessage oauthDuplicate = await client.PostAsJsonAsync($"/api/1.0/admin/credentials/oauth2/{oauthId}", oauthRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, oauthDuplicate.StatusCode);

        using HttpResponseMessage oauthUpdateMissing = await client.PutAsJsonAsync($"/api/1.0/admin/credentials/oauth2/{missingId}", new OAuth2CredentialRequest("https://idp.example.test/token", "client", "secret", null), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, oauthUpdateMissing.StatusCode);

        using HttpResponseMessage oauthUpdate = await client.PutAsJsonAsync($"/api/1.0/admin/credentials/oauth2/{oauthId}", new OAuth2CredentialRequest("https://idp.example.test/oauth2/v2/token", "pulse-client", "", "api.read api.write"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, oauthUpdate.StatusCode);

        using HttpResponseMessage listResponse = await client.GetAsync("/api/1.0/admin/credentials", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        string listBody = await listResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains(apiKeyId, listBody, StringComparison.Ordinal);
        Assert.Contains(oauthId, listBody, StringComparison.Ordinal);

        List<CredentialOverview> ids = await client.GetFromJsonAsync<List<CredentialOverview>>("/api/1.0/admin/credentials/ids", s_json, cancellationToken: TestContext.Current.CancellationToken) ?? [];
        Assert.Contains(ids, c => c.Id == apiKeyId && c.Type == CredentialType.ApiKey);
        Assert.Contains(ids, c => c.Id == oauthId && c.Type == CredentialType.OAuth2);

        using HttpResponseMessage apiKeyDelete = await client.DeleteAsync($"/api/1.0/admin/credentials/apikey/{apiKeyId}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, apiKeyDelete.StatusCode);

        using HttpResponseMessage oauthDelete = await client.DeleteAsync($"/api/1.0/admin/credentials/oauth2/{oauthId}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, oauthDelete.StatusCode);

        List<CredentialOverview> afterDelete = await client.GetFromJsonAsync<List<CredentialOverview>>("/api/1.0/admin/credentials/ids", s_json, cancellationToken: TestContext.Current.CancellationToken) ?? [];
        Assert.DoesNotContain(afterDelete, c => c.Id == apiKeyId || c.Id == oauthId);
    }

    [Fact]
    public async Task UserRoutes_CreateConflictUpdateRolesRenameAndDelete()
    {
        using HttpClient client = _factory!.CreateClient();
        string userId = AzuriteFixture.UniqueId("user");
        string missingId = AzuriteFixture.UniqueId("missing-user");

        UserCreateOrUpdateRequest createRequest = new("Initial Name", [AuthSetup.CredentialsPolicy]);
        using HttpResponseMessage createResponse = await client.PostAsJsonAsync($"/api/1.0/admin/users/{userId}", createRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using HttpResponseMessage duplicateResponse = await client.PostAsJsonAsync($"/api/1.0/admin/users/{userId}", createRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        JsonElement created = await GetJsonAsync(client, $"/api/1.0/admin/users/{userId}");
        Assert.Equal("Initial Name", created.GetProperty("nickname").GetString());
        Assert.Equal(AuthSetup.CredentialsPolicy, Assert.Single(created.GetProperty("roles").EnumerateArray()).GetString());

        JsonElement users = await GetJsonAsync(client, "/api/1.0/admin/users");
        Assert.Contains(users.EnumerateArray(), u => u.GetProperty("id").GetString() == userId);

        UserCreateOrUpdateRequest escalate = new("Escalated", ["Owner"]);
        using HttpResponseMessage escalation = await client.PutAsJsonAsync($"/api/1.0/admin/users/{userId}", escalate, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, escalation.StatusCode);

        UserCreateOrUpdateRequest updateRequest = new("Updated Name", [AuthSetup.ApiKeyPolicy]);
        using HttpResponseMessage updateResponse = await client.PutAsJsonAsync($"/api/1.0/admin/users/{userId}", updateRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, updateResponse.StatusCode);

        JsonElement updated = await GetJsonAsync(client, $"/api/1.0/admin/users/{userId}");
        Assert.Equal("Updated Name", updated.GetProperty("nickname").GetString());
        Assert.Equal(AuthSetup.ApiKeyPolicy, Assert.Single(updated.GetProperty("roles").EnumerateArray()).GetString());

        using HttpResponseMessage updateMissing = await client.PutAsJsonAsync($"/api/1.0/admin/users/{missingId}", new UserCreateOrUpdateRequest("Nobody", null), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, updateMissing.StatusCode);

        using HttpResponseMessage renameResponse = await client.PutAsJsonAsync($"/api/1.0/admin/users/{userId}/name", new RenameUserRequest("Renamed User"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, renameResponse.StatusCode);

        JsonElement renamed = await GetJsonAsync(client, $"/api/1.0/admin/users/{userId}");
        Assert.Equal("Renamed User", renamed.GetProperty("nickname").GetString());

        using HttpResponseMessage renameMissing = await client.PutAsJsonAsync($"/api/1.0/admin/users/{missingId}/name", new RenameUserRequest("Nobody"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, renameMissing.StatusCode);

        using HttpResponseMessage deleteResponse = await client.DeleteAsync($"/api/1.0/admin/users/{userId}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        using HttpResponseMessage getDeleted = await client.GetAsync($"/api/1.0/admin/users/{userId}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, getDeleted.StatusCode);

        using HttpResponseMessage deleteAgain = await client.DeleteAsync($"/api/1.0/admin/users/{userId}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);
    }

    [Fact]
    public async Task WebhookRoutes_CreateUpdateToggleDeleteAndValidate()
    {
        using HttpClient client = _factory!.CreateClient();
        string group = AzuriteFixture.UniqueId("hooks");
        string missingId = AzuriteFixture.UniqueId("missing-hook");

        WebhookCreationRequest createRequest = new(
            Type: WebhookType.StateChange,
            Secret: "s3cret",
            Group: group,
            Name: "orders",
            Location: "https://example.test/hook",
            Enabled: true,
            Credential: null);

        using HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/1.0/admin/webhooks", createRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        List<WebhookEntry> hooks = await client.GetFromJsonAsync<List<WebhookEntry>>("/api/1.0/admin/webhooks", s_json, cancellationToken: TestContext.Current.CancellationToken) ?? [];
        WebhookEntry created = Assert.Single(hooks, h => h.Group == group);
        Assert.Equal("orders", created.Name);
        Assert.True(created.Enabled);
        Assert.Equal(WebhookType.StateChange, created.Type);

        WebhookEntry? fetched = await client.GetFromJsonAsync<WebhookEntry>($"/api/1.0/admin/webhooks/{created.Id}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("https://example.test/hook", fetched?.Location);

        string credentialId = AzuriteFixture.UniqueId("hook-cred");
        WebhookUpdateRequest updateRequest = new(
            Type: WebhookType.All,
            Group: group,
            Name: "orders-v2",
            Location: "https://example.test/hook-v2",
            Enabled: true,
            Credential: new CredentialOverview(CredentialType.Basic, credentialId));

        using HttpResponseMessage updateResponse = await client.PutAsJsonAsync($"/api/1.0/admin/webhooks/{created.Id}", updateRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, updateResponse.StatusCode);

        WebhookEntry? updated = await client.GetFromJsonAsync<WebhookEntry>($"/api/1.0/admin/webhooks/{created.Id}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(updated);
        Assert.Equal("orders-v2", updated.Name);
        Assert.Equal(WebhookType.All, updated.Type);
        Assert.Equal(credentialId, updated.Credential?.Id);

        using HttpResponseMessage updateMissing = await client.PutAsJsonAsync($"/api/1.0/admin/webhooks/{missingId}", updateRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, updateMissing.StatusCode);

        using HttpResponseMessage disableResponse = await client.PutAsync($"/api/1.0/admin/webhooks/{created.Id}/false", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, disableResponse.StatusCode);

        WebhookEntry? disabled = await client.GetFromJsonAsync<WebhookEntry>($"/api/1.0/admin/webhooks/{created.Id}", s_json, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(disabled?.Enabled);

        using HttpResponseMessage toggleMissing = await client.PutAsync($"/api/1.0/admin/webhooks/{missingId}/true", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, toggleMissing.StatusCode);

        using HttpResponseMessage getMissing = await client.GetAsync($"/api/1.0/admin/webhooks/{missingId}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, getMissing.StatusCode);

        using HttpResponseMessage deleteResponse = await client.DeleteAsync($"/api/1.0/admin/webhooks/{created.Id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        using HttpResponseMessage deleteAgain = await client.DeleteAsync($"/api/1.0/admin/webhooks/{created.Id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);

        using HttpResponseMessage getDeleted = await client.GetAsync($"/api/1.0/admin/webhooks/{created.Id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, getDeleted.StatusCode);
    }

    [Fact]
    public async Task WebhookRoutes_UnknownWebhookType_IsRejectedAsBadRequest()
    {
        using HttpClient client = _factory!.CreateClient();
        string group = AzuriteFixture.UniqueId("bad-hooks");
        string json = $$"""{"type":"NotAType","secret":"s","group":"{{group}}","name":"n","location":"https://example.test","enabled":true}""";

        using HttpResponseMessage response = await client.PostAsync("/api/1.0/admin/webhooks", new StringContent(json, Encoding.UTF8, MediaTypeNames.Application.Json), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        List<WebhookEntry> hooks = await client.GetFromJsonAsync<List<WebhookEntry>>("/api/1.0/admin/webhooks", s_json, cancellationToken: TestContext.Current.CancellationToken) ?? [];
        Assert.DoesNotContain(hooks, h => h.Group == group);
    }

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static async Task<PulseEntry> FindOverviewEntryAsync(HttpClient client, string group, string name)
    {
        List<PulseEntry> entries = await client.GetFromJsonAsync<List<PulseEntry>>("/api/1.0/admin/configurations", s_json) ?? [];
        PulseEntry? entry = entries.SingleOrDefault(e => e.Type == PulseEntryType.Normal && e.Group == group && e.Name == name);
        Assert.NotNull(entry);
        return entry;
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        internal const string SchemeName = "TestAdminExtended";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            Claim[] claims =
            [
                new(ClaimTypes.Name, "test-admin"),
                new(ClaimTypes.Role, AuthSetup.AdministratorPolicy),
                new(ClaimTypes.Role, AuthSetup.CredentialsPolicy),
                new(ClaimTypes.Role, AuthSetup.ApiKeyPolicy)
            ];

            ClaimsIdentity identity = new(claims, SchemeName);
            ClaimsPrincipal principal = new(identity);
            AuthenticationTicket ticket = new(principal, SchemeName);

            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
