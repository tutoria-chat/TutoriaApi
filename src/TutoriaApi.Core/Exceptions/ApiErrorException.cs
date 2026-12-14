namespace TutoriaApi.Core.Exceptions;

/// <summary>
/// A refusal the client branches on: HTTP status, a stable snake_case <see cref="Code"/> and a PT-BR
/// message that can be shown as is. Used by MFA and impersonation.
/// </summary>
public class ApiErrorException : Exception
{
    public int Status { get; }
    public string Code { get; }

    public ApiErrorException(int status, string code, string message) : base(message)
    {
        Status = status;
        Code = code;
    }

    public static ApiErrorException MfaUnavailable() => new(503, "mfa_unavailable",
        "A verificação em duas etapas está indisponível no momento. Tente novamente mais tarde.");

    public static ApiErrorException NotDuringImpersonation() => new(403, "not_during_impersonation",
        "Esta ação não é permitida enquanto você está entrando como outra pessoa.");
}
