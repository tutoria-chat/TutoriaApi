namespace TutoriaApi.Core.Constants;

/// <summary>Claims of an "Entrar como" (impersonation) access token.</summary>
public static class ImpersonationClaims
{
    public const string ImpersonatorId = "impersonator_id";
    public const string ImpersonatorName = "impersonator_name";
    public const string SessionId = "impersonation_session_id";
}
