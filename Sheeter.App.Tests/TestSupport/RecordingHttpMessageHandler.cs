using System.Net;
using System.Net.Http;

namespace Sheeter.App.Tests.TestSupport;

/// <summary>Counts requests instead of touching the network, answering each with 200 OK.</summary>
public sealed class RecordingHttpMessageHandler : HttpMessageHandler
{
    public List<string?> Bodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
        return new HttpResponseMessage(HttpStatusCode.OK);
    }
}
