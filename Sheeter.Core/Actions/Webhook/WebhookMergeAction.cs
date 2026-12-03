using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Sheeter.Core.Model;
using Sheeter.Core.Templating;

namespace Sheeter.Core.Actions.Webhook;

/// <summary>
/// Sends merged rows to an HTTP endpoint as JSON: one request per row, or one request carrying
/// every row as an array. Only ever runs from an explicit Run — never on load or preview. A row
/// that fails to render or post is recorded in the run summary without stopping the others.
/// </summary>
public sealed class WebhookMergeAction : IMergeAction
{
    public const string RegisteredTypeId = "webhook.post";

    public static IReadOnlyList<string> SupportedMethods { get; } = ["POST", "PUT", "PATCH", "DELETE"];

    private readonly WebhookActionConfig _config;
    private readonly HttpClient _httpClient;

    /// <param name="httpClient">Shared by the app so connections are reused; tests pass one over a
    /// fake handler.</param>
    public WebhookMergeAction(WebhookActionConfig config, HttpClient httpClient)
    {
        _config = config;
        _httpClient = httpClient;
    }

    public string TypeId => RegisteredTypeId;
    public ActionScope Scope => _config.Scope;

    public IReadOnlyList<string> GetReferencedFields() => [];

    /// <summary>The first problem that stops the action from running at all, or null.</summary>
    public static string? Validate(WebhookActionConfig config)
    {
        if (!Uri.TryCreate(config.Url?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "Enter the full http:// or https:// URL to send to.";
        }

        if (!SupportedMethods.Contains(config.Method?.Trim().ToUpperInvariant()))
        {
            return $"Choose a method: {string.Join(", ", SupportedMethods)}.";
        }

        if (config.Headers.Any(h => string.IsNullOrWhiteSpace(h.Name) && !string.IsNullOrWhiteSpace(h.Value)))
        {
            return "Every header with a value needs a name.";
        }

        return null;
    }

    public async Task<ActionRunResult> RunAsync(MergeResult rows, ActionRunContext ctx, CancellationToken ct)
    {
        var problem = Validate(_config);
        if (problem is not null)
        {
            return Result(0, [new ActionRowFailure { RowIndex = null, Message = problem }]);
        }

        return _config.Scope == ActionScope.Batch
            ? await RunBatchAsync(rows, ctx.TemplateRenderer, ct)
            : await RunPerRowAsync(rows, ctx.TemplateRenderer, ct);
    }

    private async Task<ActionRunResult> RunPerRowAsync(MergeResult rows, ITemplateRenderer renderer, CancellationToken ct)
    {
        var failures = new List<ActionRowFailure>();
        var succeeded = 0;

        for (var i = 0; i < rows.Rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var body = WebhookPayloadBuilder.BuildRow(_config, rows.Rows[i], renderer);
                await SendAsync(WebhookPayloadBuilder.ToJson(body), ct);
                succeeded++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                failures.Add(new ActionRowFailure { RowIndex = i, Message = Describe(ex) });
            }
        }

        return Result(succeeded, failures);
    }

    private async Task<ActionRunResult> RunBatchAsync(MergeResult rows, ITemplateRenderer renderer, CancellationToken ct)
    {
        var failures = new List<ActionRowFailure>();
        var bodies = new List<JsonNode?>();

        // A row that won't render is left out of the batch and reported, rather than sinking it.
        for (var i = 0; i < rows.Rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                bodies.Add(WebhookPayloadBuilder.BuildRow(_config, rows.Rows[i], renderer));
            }
            catch (Exception ex) when (ex is TemplateException or ActionException)
            {
                failures.Add(new ActionRowFailure { RowIndex = i, Message = ex.Message });
            }
        }

        if (bodies.Count == 0)
        {
            if (rows.Rows.Count == 0)
            {
                failures.Add(new ActionRowFailure { RowIndex = null, Message = "There are no rows to send, so nothing was sent." });
            }

            return Result(0, failures);
        }

        try
        {
            await SendAsync(WebhookPayloadBuilder.ToJson(WebhookPayloadBuilder.BuildBatch(_config, bodies)), ct);
            return Result(bodies.Count, failures);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            failures.Add(new ActionRowFailure { RowIndex = null, Message = Describe(ex) });
            return Result(0, failures);
        }
    }

    private async Task SendAsync(string json, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(new HttpMethod(_config.Method.Trim().ToUpperInvariant()), _config.Url.Trim())
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        foreach (var header in _config.Headers.Where(h => !string.IsNullOrWhiteSpace(h.Name)))
        {
            var name = header.Name.Trim();
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(header.Value);
            }
            else if (!request.Headers.TryAddWithoutValidation(name, header.Value))
            {
                request.Content.Headers.TryAddWithoutValidation(name, header.Value);
            }
        }

        using var response = await _httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new ActionException($"The server responded {(int)response.StatusCode} {response.ReasonPhrase}.");
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException http => $"Couldn't reach the server: {http.Message}",
        TaskCanceledException => "The request timed out.",
        FormatException format => $"A header value isn't valid: {format.Message}",
        _ => ex.Message,
    };

    private ActionRunResult Result(int succeeded, IReadOnlyList<ActionRowFailure> failures) => new()
    {
        ActionTypeId = TypeId,
        SucceededCount = succeeded,
        Failures = failures,
    };
}
