using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PulseGuard.Entities;
using System.Security.Cryptography;
using System.Text;

namespace PulseGuard.Services;

public sealed class ApiKeyService(IDbContextFactory<PulseDbContext> contextFactory, IMemoryCache cache, TimeProvider timeProvider)
{
    private readonly IDbContextFactory<PulseDbContext> _contextFactory = contextFactory;
    private static readonly TimeSpan s_cacheDuration = TimeSpan.FromMinutes(1);

    private readonly IMemoryCache _cache = cache;
    private readonly TimeProvider _timeProvider = timeProvider;

    public const string KeyPrefix = "pg_";

    public static string ComputeHash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    public static string Generate() => $"{KeyPrefix}{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_')}";

    public static (PulseApiKey ApiKey, string Key) Create(string label, int? validForDays, TimeProvider timeProvider)
    {
        string key = Generate();
        PulseApiKey apiKey = new()
        {
            Id = Guid.CreateVersion7().ToString("N"),
            KeyHash = ComputeHash(key),
            Label = label,
            Created = timeProvider.GetUtcNow(),
            ValidFor = validForDays
        };

        return (apiKey, key);
    }

    public async Task<PulseApiKey?> FindValidAsync(string key, CancellationToken token)
    {
        string keyHash = ComputeHash(key);
        string cacheKey = GetCacheKey(keyHash);

        if (!_cache.TryGetValue(cacheKey, out PulseApiKey? apiKey))
        {
            await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);
            apiKey = await context.ApiKeys.FindAsync([PulseApiKey.Partition, keyHash], token);

            if (apiKey is null || !IsValid(apiKey))
            {
                return null;
            }

            _cache.Set(cacheKey, apiKey, new MemoryCacheEntryOptions
            {
                AbsoluteExpiration = GetCacheExpiration(apiKey)
            });
        }

        if (apiKey is not null && IsValid(apiKey))
        {
            return apiKey;
        }

        _cache.Remove(cacheKey);
        return null;
    }

    public void RemoveFromCache(string keyHash) => _cache.Remove(GetCacheKey(keyHash));

    private static string GetCacheKey(string keyHash) => $"api-key-auth:{keyHash}";

    private DateTimeOffset GetCacheExpiration(PulseApiKey apiKey)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset cacheExpiration = now.Add(s_cacheDuration);

        if (apiKey.ValidFor is int validFor)
        {
            DateTimeOffset keyExpiration = apiKey.Created.AddDays(validFor);
            if (keyExpiration < cacheExpiration)
            {
                cacheExpiration = keyExpiration;
            }
        }

        return cacheExpiration;
    }

    private bool IsValid(PulseApiKey apiKey)
    {
        if (apiKey.ValidFor is not int validFor)
        {
            return true;
        }

        try
        {
            return _timeProvider.GetUtcNow() < apiKey.Created.AddDays(validFor);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
