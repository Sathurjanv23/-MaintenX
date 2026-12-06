namespace MaintenX.Api.Application.Auth.Services;

public sealed class EmailDeliveryUnavailableException : InvalidOperationException
{
    public EmailDeliveryUnavailableException(string message)
        : base(message)
    {
    }
}
