using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using System.Net;
using System.Net.Mime;
using System.Text;

namespace PulseGuard.Tests;

public sealed class OAuth2CredentialsServiceTests
{
    [Fact]
    public static void TokenResponse_DeserializesSuccessPayload_WithSourceGeneratedContext()
    {
        const string json = """{"access_token":"abc123","token_type":"Bearer","expires_in":3600}""";

        OAuth2CredentialsService.TokenResponse? response = PulseSerializerContext.Default.TokenResponse.Deserialize(json);

        Assert.NotNull(response);
        Assert.Equal("abc123", response.AccessToken);
        Assert.Equal("Bearer", response.TokenType);
        Assert.Equal(3600, response.ExpiresIn);
        Assert.Null(response.Error);
        Assert.Null(response.ErrorDescription);
    }

    [Fact]
    public static void TokenResponse_DeserializesErrorPayload_WithSourceGeneratedContext()
    {
        const string json = """{"error":"invalid_client","error_description":"Client authentication failed."}""";

        OAuth2CredentialsService.TokenResponse? response = PulseSerializerContext.Default.TokenResponse.Deserialize(json);

        Assert.NotNull(response);
        Assert.Null(response.AccessToken);
        Assert.Equal("invalid_client", response.Error);
        Assert.Equal("Client authentication failed.", response.ErrorDescription);
    }

    [Fact]
    public static async Task TokenRequestClient_CancellationWhileWaitingForRefresh_DoesNotCorruptSemaphore()
    {
        TaskCompletionSource firstRequestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource allowFirstRequestToFinish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int callCount = 0;

        using StubHttpMessageHandler handler = new(async ct =>
        {
            int call = Interlocked.Increment(ref callCount);
            if (call is 1)
            {
                firstRequestStarted.SetResult();
                await allowFirstRequestToFinish.Task.WaitAsync(ct);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"access_token":"token-value","token_type":"Bearer","expires_in":3600}""",
                    Encoding.UTF8,
                    MediaTypeNames.Application.Json)
            };
        });

        using HttpClient httpClient = new(handler);
        StubHttpClientFactory factory = new(httpClient);
        OAuth2Credentials credentials = new()
        {
            Id = "test-cred",
            TokenEndpoint = "https://idp.example.com/oauth2/token",
            ClientId = "client-id",
            ClientSecret = "client-secret"
        };

        using OAuth2CredentialsService.TokenRequestClient client = new(factory, credentials, TimeProvider.System);

        Task<ApiAccessToken> firstTask = client.GetTokenAsync(CancellationToken.None);
        await firstRequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        using CancellationTokenSource cancelledWaiterCts = new();
        Task<ApiAccessToken> cancelledWaiterTask = client.GetTokenAsync(cancelledWaiterCts.Token);

        await cancelledWaiterCts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledWaiterTask);

        allowFirstRequestToFinish.SetResult();

        ApiAccessToken firstToken = await firstTask;
        Assert.Equal("token-value", firstToken.AccessToken);
        Assert.Equal("Bearer", firstToken.TokenType);

        ApiAccessToken subsequentToken = await client.GetTokenAsync(CancellationToken.None);
        Assert.Equal("token-value", subsequentToken.AccessToken);
        Assert.Equal(1, callCount);
    }

    [Fact]
    public static async Task TokenRequestClient_UsesCachedTokenUntilExpired_ThenRefetchesAfterAdvancingTimeProvider()
    {
        ManualTimeProvider timeProvider = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        int callCount = 0;

        using StubHttpMessageHandler handler = new(_ =>
        {
            int call = Interlocked.Increment(ref callCount);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $$$"""{"access_token":"token-{{{call}}}","token_type":"Bearer","expires_in":3600}""",
                    Encoding.UTF8,
                    MediaTypeNames.Application.Json)
            });
        });

        using HttpClient httpClient = new(handler);
        StubHttpClientFactory factory = new(httpClient);
        OAuth2Credentials credentials = new()
        {
            Id = "expiring-cred",
            TokenEndpoint = "https://idp.example.com/oauth2/token",
            ClientId = "client-id",
            ClientSecret = "client-secret"
        };

        using OAuth2CredentialsService.TokenRequestClient client = new(factory, credentials, timeProvider);

        ApiAccessToken first = await client.GetTokenAsync(CancellationToken.None);
        Assert.Equal("token-1", first.AccessToken);
        Assert.Equal(1, callCount);

        // ExpiresIn (60m) - 1m buffer = 59m validity window
        timeProvider.Advance(TimeSpan.FromMinutes(58));
        ApiAccessToken cached = await client.GetTokenAsync(CancellationToken.None);
        Assert.Equal("token-1", cached.AccessToken);
        Assert.Equal(1, callCount);

        timeProvider.Advance(TimeSpan.FromMinutes(1));
        ApiAccessToken refreshed = await client.GetTokenAsync(CancellationToken.None);
        Assert.Equal("token-2", refreshed.AccessToken);
        Assert.Equal(2, callCount);
    }

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHttpMessageHandler(Func<CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(cancellationToken);
    }
}