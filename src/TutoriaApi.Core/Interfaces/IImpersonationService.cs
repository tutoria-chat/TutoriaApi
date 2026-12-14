using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public sealed record ImpersonationStart(string AccessToken, DateTime ExpiresAt, User User, int SessionId);

/// <summary>
/// "Entrar como": a super admin acts as any active staff member who is not a super admin; a manager as
/// the active professors, tutors and platform coordinators of their own institution. Never students,
/// never oneself, never from inside an impersonation. The token is for the target with
/// <c>impersonator_id</c>/<c>impersonator_name</c>, lives 60 minutes and has no refresh token.
/// Start and end are audit-logged with the reason. Refusals throw <see cref="Exceptions.ApiErrorException"/>.
/// </summary>
public interface IImpersonationService
{
    public const int TokenMinutes = 60;
    public const int MinReasonLength = 5;
    public const int MaxReasonLength = 500;

    Task<ImpersonationStart> StartAsync(int actorUserId, int targetUserId, string? reason);

    /// <summary>Ends the session the token belongs to (idempotent) and audits it.</summary>
    Task StopAsync(int impersonatorUserId, int targetUserId, int sessionId);

    Task<bool> IsSessionActiveAsync(int sessionId);
}
