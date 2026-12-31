using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using System.Text.Json;

namespace PulseGuard.Checks.Implementations;

internal sealed class JsonPulseCheck(HttpClient client, PulseConfiguration options, AuthHeader? authorization, ILogger<PulseCheck> logger) : PulseCheck(client, options, authorization)
{
    private static readonly JsonDocumentOptions s_lenientJsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private readonly ILogger<PulseCheck> _logger = logger;

    protected override async Task<PulseReport> CreateReport(HttpResponseMessage response, CancellationToken token)
    {
        string pulseResponse = await response.Content.ReadAsStringAsync(token);
        if (string.IsNullOrWhiteSpace(pulseResponse))
        {
            _logger.PulseCheckFailedWithNullResponse();
            return PulseReport.Fail(Options, "Pulse check failed with null response", null);
        }

        if (!IsJsonSubset(Options.ComparisonValue, pulseResponse))
        {
            _logger.PulseCheckFailedDueToMismatchedJson();
            return PulseReport.Fail(Options, "Pulse check failed due to mismatched JSON", pulseResponse);
        }

        _logger.PulseCheckCompletedHealthy();
        return PulseReport.Success(Options);
    }

    internal static bool IsJsonSubset(string subsetJson, string fullJson)
    {
        if (string.IsNullOrWhiteSpace(subsetJson) || string.IsNullOrWhiteSpace(fullJson))
        {
            return false;
        }

        try
        {
            using JsonDocument subsetDocument = JsonDocument.Parse(subsetJson, s_lenientJsonOptions);
            using JsonDocument fullDocument = JsonDocument.Parse(fullJson, s_lenientJsonOptions);

            if (subsetDocument.RootElement.ValueKind is not JsonValueKind.Object
                || fullDocument.RootElement.ValueKind is not JsonValueKind.Object)
            {
                return false;
            }

            Dictionary<string, JsonElement> subsetProperties = ToLastKeyWinsDictionary(subsetDocument.RootElement);
            Dictionary<string, JsonElement> fullProperties = ToLastKeyWinsDictionary(fullDocument.RootElement);

            foreach ((string key, JsonElement subsetValue) in subsetProperties)
            {
                if (!fullProperties.TryGetValue(key, out JsonElement fullValue)
                    || !JsonElement.DeepEquals(subsetValue, fullValue))
                {
                    return false;
                }
            }

            return true;
        }
        catch (JsonException)
        {
            // Handle invalid JSON format
            return false;
        }
    }

    private static Dictionary<string, JsonElement> ToLastKeyWinsDictionary(JsonElement obj)
    {
        Dictionary<string, JsonElement> properties = [];
        foreach (JsonProperty property in obj.EnumerateObject())
        {
            properties[property.Name] = property.Value;
        }

        return properties;
    }
}