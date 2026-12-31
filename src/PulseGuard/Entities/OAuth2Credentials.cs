using System.Diagnostics.CodeAnalysis;

namespace PulseGuard.Entities;

public sealed class OAuth2Credentials : ExternalCredential
{
    public const string Partition = "OAuth2Credentials";

    public string TokenEndpoint { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string? Scopes { get; set; }

    public OAuth2Credentials() => PartitionKey = Partition;
}

internal sealed class OAuth2CredentialsComparer : IEqualityComparer<OAuth2Credentials>
{
    public static OAuth2CredentialsComparer Instance { get; } = new();
    public bool Equals(OAuth2Credentials? x, OAuth2Credentials? y)
    {
        if (x is null && y is null)
        {
            return true;
        }

        if (x is null || y is null)
        {
            return false;
        }

        return x.TokenEndpoint == y.TokenEndpoint &&
               x.ClientId == y.ClientId &&
               x.ClientSecret == y.ClientSecret &&
               x.Scopes == y.Scopes;
    }

    public int GetHashCode([DisallowNull] OAuth2Credentials obj) => HashCode.Combine(obj.TokenEndpoint, obj.ClientId, obj.ClientSecret, obj.Scopes);
}
