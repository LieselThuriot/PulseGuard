using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;
using PulseGuard.Models;
using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace PulseGuard.Services;

public sealed class OAuth2CredentialsService(IDbContextFactory<PulseDbContext> contextFactory, IHttpClientFactory httpClientFactory, EncryptionService encryptionService, TimeProvider timeProvider) : IDisposable
{
    private readonly IDbContextFactory<PulseDbContext> _contextFactory = contextFactory;
    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
    private readonly EncryptionService _encryptionService = encryptionService;
    private readonly TimeProvider _timeProvider = timeProvider;
    private readonly ConcurrentDictionary<OAuth2Credentials, TokenRequestClient> _clients = new(OAuth2CredentialsComparer.Instance);

    public async Task<ApiAccessToken> GetAsync(string id, CancellationToken token)
    {
        await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);
        OAuth2Credentials clientCredentials = await context.OAuth2Credentials.FindAsync([OAuth2Credentials.Partition, id], token)
                                             ?? throw new InvalidOperationException($"Client credentials with id '{id}' not found");

        clientCredentials.ClientSecret = _encryptionService.Decrypt(clientCredentials.ClientSecret);
        var client = _clients.GetOrAdd(clientCredentials, _ => new TokenRequestClient(_httpClientFactory, clientCredentials, _timeProvider));

        return await client.GetTokenAsync(token);
    }

    public void Purge(OAuth2Credentials clientCredentials)
    {
        if (_clients.TryRemove(clientCredentials, out TokenRequestClient? client))
        {
            client.Dispose();
        }
    }

    public void Dispose()
    {
        foreach (var key in _clients.Keys)
        {
            if (_clients.TryRemove(key, out TokenRequestClient? client))
            {
                client.Dispose();
            }
        }
    }

    internal sealed class TokenRequestClient(IHttpClientFactory httpClientFactory, OAuth2Credentials clientCredentials, TimeProvider timeProvider) : IDisposable
    {
        private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
        private readonly OAuth2Credentials _clientCredentials = clientCredentials;
        private readonly TimeProvider _timeProvider = timeProvider;
        private readonly SemaphoreSlim _readLock = new(1, 1);

        private ApiAccessToken? _accessToken;

        public void Dispose()
        {
            _readLock.Dispose();
        }

        public Task<ApiAccessToken> GetTokenAsync(CancellationToken cancellationToken)
        {
            var currentAccessToken = _accessToken;

            if (currentAccessToken?.IsValid(_timeProvider.GetUtcNow().UtcDateTime) is true)
            {
                return Task.FromResult(currentAccessToken);
            }

            return GetTokenLockedAsync(cancellationToken);
        }

        private async Task<ApiAccessToken> GetTokenLockedAsync(CancellationToken cancellationToken)
        {
            await _readLock.WaitAsync(cancellationToken);

            try
            {
                // Check again, access token might already be refreshed.
                var currentAccessToken = _accessToken;
                if (currentAccessToken?.IsValid(_timeProvider.GetUtcNow().UtcDateTime) is true)
                {
                    return currentAccessToken;
                }

                return _accessToken = await GetNewTokenAsync(cancellationToken);
            }
            finally
            {
                _readLock.Release();
            }
        }

        private async Task<ApiAccessToken> GetNewTokenAsync(CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _clientCredentials.TokenEndpoint);

            var form = new List<KeyValuePair<string, string>>(4)
            {
                KeyValuePair.Create("grant_type", "client_credentials"),
                KeyValuePair.Create("client_id", _clientCredentials.ClientId)
            };

            if (!string.IsNullOrWhiteSpace(_clientCredentials.ClientSecret))
            {
                form.Add(KeyValuePair.Create("client_secret", _clientCredentials.ClientSecret));
            }

            if (!string.IsNullOrWhiteSpace(_clientCredentials.Scopes))
            {
                form.Add(KeyValuePair.Create("scope", _clientCredentials.Scopes));
            }

            request.Content = new FormUrlEncodedContent(form);

            var client = _httpClientFactory.CreateClient("TokenRequest");

            using var responseMsg = await client.SendAsync(request, cancellationToken);

            if (!responseMsg.IsSuccessStatusCode)
            {
                throw CouldNotGetToken(null);
            }

            string content = await responseMsg.Content.ReadAsStringAsync(cancellationToken);

            var response = PulseSerializerContext.Default.TokenResponse.Deserialize(content);

            if (response is null || !string.IsNullOrEmpty(response.Error))
            {
                throw CouldNotGetToken(response);
            }

            return new(response.AccessToken!, response.TokenType!, TimeSpan.FromSeconds(response.ExpiresIn.GetValueOrDefault()), _timeProvider.GetUtcNow().UtcDateTime);
        }

        private static Exception CouldNotGetToken(TokenResponse? response)
        {
            if (response is null)
            {
                return new Exception("Token request failed");
            }

            return new Exception(response.ErrorDescription ?? response.Error ?? "Could not request token");
        }
    }

    public sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }
        [JsonPropertyName("token_type")]
        public string? TokenType { get; set; }
        [JsonPropertyName("expires_in")]
        public int? ExpiresIn { get; set; }
        [JsonPropertyName("error")]
        public string? Error { get; set; }
        [JsonPropertyName("error_description")]
        public string? ErrorDescription { get; set; }
    }
}

public sealed record ApiAccessToken(string AccessToken, string TokenType, TimeSpan ExpiresIn, DateTime Creation)
{
    public bool IsValid() => IsValid(DateTime.UtcNow);
    public bool IsValid(DateTime utcNow) => (Creation + GetExpiration()) > utcNow;
    public TimeSpan GetExpiration() => ExpiresIn - TimeSpan.FromMinutes(1);
}