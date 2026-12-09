namespace Sheeter.Core.Actions.Webhook;

/// <summary>
/// Persisted settings for <see cref="WebhookMergeAction"/>. Every field is optional with a
/// default, so a half-configured action still saves, and projects saved before a field existed
/// still load.
/// </summary>
public sealed class WebhookActionConfig : ActionConfig
{
    /// <summary>Absolute http(s) URL the request is sent to.</summary>
    public string Url { get; init; } = string.Empty;

    /// <summary>One of <see cref="WebhookMergeAction.SupportedMethods"/>.</summary>
    public string Method { get; init; } = "POST";

    public IReadOnlyList<WebhookHeader> Headers { get; init; } = [];

    /// <summary>Scriban template rendered per row into a JSON value. Left empty, each row is sent
    /// as a JSON object of its merged fields, keyed by their full names (e.g. "Orders.Status").</summary>
    public string BodyTemplate { get; init; } = string.Empty;

    /// <summary><see cref="ActionScope.PerRow"/> sends one request per row;
    /// <see cref="ActionScope.Batch"/> sends one request whose body is a JSON array of every row's
    /// rendered body.</summary>
    public ActionScope Scope { get; init; } = ActionScope.PerRow;

    /// <summary>Batch only: when set, the array is wrapped in an object under this property name
    /// (<c>{ "rows": [ ... ] }</c>) instead of being sent bare.</summary>
    public string? BatchWrapperProperty { get; init; }
}

public sealed class WebhookHeader
{
    public string Name { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}
