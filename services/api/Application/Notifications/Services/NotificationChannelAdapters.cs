namespace MaintenX.Api.Application.Notifications.Services;

using System.Text.Encodings.Web;
using System.Text.Json;
using MaintenX.Api.Domain.Notifications;
using Microsoft.Extensions.Logging;

public sealed record NotificationRenderedMessage(
    string Severity,
    string Title,
    string Body,
    string HtmlBody);

public interface INotificationEmailSender
{
    Task<(bool Success, string? ProviderMessageId, string? ErrorCode, string? ErrorMessage, bool Transient)> SendAsync(
        string recipientEmail,
        string subject,
        string plainBody,
        string htmlBody,
        CancellationToken ct = default);
}

public sealed class FailClosedNotificationEmailSender : INotificationEmailSender
{
    private readonly ILogger<FailClosedNotificationEmailSender> _logger;

    public FailClosedNotificationEmailSender(ILogger<FailClosedNotificationEmailSender> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<(bool Success, string? ProviderMessageId, string? ErrorCode, string? ErrorMessage, bool Transient)> SendAsync(
        string recipientEmail,
        string subject,
        string plainBody,
        string htmlBody,
        CancellationToken ct = default)
    {
        _logger.LogWarning("Notification email provider is not configured; skipping external delivery for subject {Subject}.", subject);
        return Task.FromResult<(bool, string?, string?, string?, bool)>(
            (false, null, "EMAIL_PROVIDER_UNCONFIGURED", "External notification email provider is not configured.", false));
    }
}

public static class NotificationMessageFormatter
{
    public static NotificationRenderedMessage Format(NotificationOutboxEvent evt)
    {
        string refNum = "Work Order";
        string title = string.Empty;
        string priority = "Medium";
        string status = string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(evt.PayloadJson);
            if (doc.RootElement.TryGetProperty("referenceNumber", out var rEl)) refNum = rEl.GetString() ?? refNum;
            if (doc.RootElement.TryGetProperty("title", out var tEl)) title = tEl.GetString() ?? string.Empty;
            if (doc.RootElement.TryGetProperty("priority", out var pEl)) priority = pEl.GetString() ?? priority;
            if (doc.RootElement.TryGetProperty("status", out var sEl)) status = sEl.GetString() ?? string.Empty;
        }
        catch (JsonException)
        {
        }

        var severity = priority.Equals("Emergency", StringComparison.OrdinalIgnoreCase) ||
                       priority.Equals("High", StringComparison.OrdinalIgnoreCase)
            ? "Warning"
            : "Info";

        var renderedTitle = $"{evt.EventType}: {refNum}";
        var renderedBody = string.IsNullOrWhiteSpace(title)
            ? $"{refNum} transitioned to {status}."
            : $"{refNum} ({title}) — Status: {status}, Priority: {priority}.";

        var enc = HtmlEncoder.Default;
        var html = $"<p><strong>{enc.Encode(renderedTitle)}</strong></p><p>{enc.Encode(renderedBody)}</p>";
        return new NotificationRenderedMessage(severity, renderedTitle, renderedBody, html);
    }
}
