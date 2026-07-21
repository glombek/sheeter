using MimeKit;
using Sheeter.Core.Model;
using Sheeter.Core.Templating;

namespace Sheeter.Core.Actions.Email;

/// <summary>
/// Renders subject/HTML body templates per row and writes a <c>.eml</c> file for manual review.
/// The flagship v1 action, but not special-cased anywhere else in Core — it's just the first
/// <see cref="IMergeAction"/> implementation.
/// </summary>
public sealed class EmailMergeAction : IMergeAction
{
    public const string RegisteredTypeId = "email.generate";

    private readonly EmailActionConfig _config;

    public EmailMergeAction(EmailActionConfig config)
    {
        _config = config;
    }

    public string TypeId => RegisteredTypeId;
    public ActionScope Scope => ActionScope.PerRow;

    public IReadOnlyList<string> GetReferencedFields() => [_config.ToField];

    public Task<ActionRunResult> RunAsync(MergeResult rows, ActionRunContext ctx, CancellationToken ct)
    {
        var failures = new List<ActionRowFailure>();
        var succeeded = 0;

        for (var i = 0; i < rows.Rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows.Rows[i];

            try
            {
                var recipient = row[_config.ToField]?.ToString();
                if (string.IsNullOrWhiteSpace(recipient))
                {
                    throw new ActionException($"Row is missing a value for To-field '{_config.ToField}'.");
                }

                var subject = ctx.TemplateRenderer.Render(_config.SubjectTemplate, row.Fields);
                var renderedBody = ctx.TemplateRenderer.Render(_config.BodyTemplate, row.Fields);
                var htmlBody = _config.BodyFormat == EmailBodyFormat.Markdown
                    ? MarkdownRenderer.ToHtml(renderedBody)
                    : renderedBody;

                var message = new MimeMessage();
                message.From.Add(string.IsNullOrWhiteSpace(_config.FromName)
                    ? MailboxAddress.Parse(_config.FromAddress)
                    : new MailboxAddress(_config.FromName, _config.FromAddress));
                message.To.Add(MailboxAddress.Parse(recipient));
                message.Subject = subject;
                message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

                EmlWriter.Write(message, _config.OutputDirectory, $"row-{i + 1}");
                succeeded++;
            }
            catch (Exception ex)
            {
                failures.Add(new ActionRowFailure { RowIndex = i, Message = ex.Message });
            }
        }

        return Task.FromResult(new ActionRunResult
        {
            ActionTypeId = TypeId,
            SucceededCount = succeeded,
            Failures = failures,
        });
    }
}
