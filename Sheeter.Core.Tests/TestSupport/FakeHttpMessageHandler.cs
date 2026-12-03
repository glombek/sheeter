using System.Net;

namespace Sheeter.Core.Tests.TestSupport;

/// <summary>Records every request instead of touching the network, and answers with whatever
/// <see cref="Respond"/> returns (200 OK by default).</summary>
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    public sealed record SentRequest(HttpMethod Method, Uri? Uri, string? Body, string? ContentType, IReadOnlyDictionary<string, string> Headers);

    public List<SentRequest> Requests { get; } = [];

    public Func<SentRequest, int, HttpResponseMessage> Respond { get; set; } = (_, _) => new HttpResponseMessage(HttpStatusCode.OK);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var sent = new SentRequest(
            request.Method,
            request.RequestUri,
            request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken),
            request.Content?.Headers.ContentType?.MediaType,
            headers);
        Requests.Add(sent);
        return Respond(sent, Requests.Count - 1);
    }
}
