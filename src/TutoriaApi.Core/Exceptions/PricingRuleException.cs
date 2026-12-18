namespace TutoriaApi.Core.Exceptions;

/// <summary>
/// A pricing or contract refusal the dashboard branches on, with optional details (for example the field
/// that does not match the formula, or the minimum a price is below).
/// </summary>
public class PricingRuleException : ApiErrorException
{
    public object? Details { get; }

    public PricingRuleException(int status, string code, string message, object? details = null)
        : base(status, code, message)
    {
        Details = details;
    }
}
