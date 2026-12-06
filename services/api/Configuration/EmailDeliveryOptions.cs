namespace MaintenX.Api.Configuration;

public sealed class EmailDeliveryOptions
{
    public const string SectionName = "EmailDelivery";

    public bool Enabled { get; set; }

    public string? SmtpHost { get; set; }

    public int SmtpPort { get; set; } = 1025;

    public bool UseSsl { get; set; }

    public string FromAddress { get; set; } = "no-reply@maintenx.local";

    public string? VerificationBaseUrl { get; set; }
}
