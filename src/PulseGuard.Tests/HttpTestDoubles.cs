using System.Net;

namespace PulseGuard.Tests;

internal sealed record CapturedRequest(HttpMethod Method, string Url, IReadOnlyDictionary<string, string[]> Headers);

internal sealed class FakeHttpMessageHandler(Func<CapturedRequest, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
{
    private readonly List<CapturedRequest> _requests = [];

    public IReadOnlyList<CapturedRequest> Requests => _requests;

    public static FakeHttpMessageHandler Respond(HttpStatusCode statusCode, string body)
        => new((_, _) => Task.FromResult(CreateResponse(statusCode, body)));

    public static HttpResponseMessage CreateResponse(HttpStatusCode statusCode, string body)
        => new(statusCode) { Content = new StringContent(body) };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CapturedRequest captured = new(
            request.Method,
            request.RequestUri!.AbsoluteUri,
            request.Headers.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.OrdinalIgnoreCase));

        _requests.Add(captured);
        return responder(captured, cancellationToken);
    }
}
