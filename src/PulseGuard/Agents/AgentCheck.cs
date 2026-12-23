using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using System.Net.Mime;
using System.Text;

namespace PulseGuard.Agents;

public interface IAgentCheck
{
    public Task<IReadOnlyList<AgentReport>> CheckAsync(CancellationToken token);
}

public abstract class AgentCheck(IReadOnlyList<PulseAgentConfiguration> options) : IAgentCheck
{
    public IReadOnlyList<PulseAgentConfiguration> Options { get; } = options;

    public abstract Task<IReadOnlyList<AgentReport>> CheckAsync(CancellationToken token);

    protected internal static double? LargerThanZero(double? value) => value is double v && double.IsFinite(v) && v > 0 ? v : null;
}

public abstract class HttpAgentCheck(HttpClient client, IReadOnlyList<PulseAgentConfiguration> options, AuthHeader? authorization) : AgentCheck(options)
{
    private readonly HttpClient _client = client;
    private readonly AuthHeader? _authorization = authorization;

    protected async Task<HttpResponseMessage> Post(string body, PulseAgentConfiguration options, CancellationToken token)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, options.Location)
        {
            Content = new StringContent(body, Encoding.UTF8, MediaTypeNames.Application.Json)
        };

        return await Send(request, options, token);
    }

    protected Task<HttpResponseMessage> Send(HttpRequestMessage request, PulseAgentConfiguration options, CancellationToken token)
    {
        foreach ((string name, string value) in options.GetHeaders())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        _authorization?.ApplyTo(request);
        return _client.SendAsync(request, token);
    }

    protected async Task<HttpResponseMessage> Get(string url, IEnumerable<(string name, string values)> headers, CancellationToken token)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, url);

        foreach ((string name, string value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        _authorization?.ApplyTo(request);
        return await _client.SendAsync(request, token);
    }
}