using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Infrastructure.Services;

/// <inheritdoc cref="IImpersonationService"/>
public class ImpersonationService : IImpersonationService
{
    private static readonly string[] SuperAdminTargets =
        { UserTypes.Manager, UserTypes.Tutor, UserTypes.PlatformCoordinator, UserTypes.Professor };

    private static readonly string[] ManagerTargets =
        { UserTypes.Tutor, UserTypes.PlatformCoordinator, UserTypes.Professor };

    private readonly IImpersonationRepository _sessions;
    private readonly IUserRepository _users;
    private readonly IUserTokenService _userTokens;
    private readonly IJwtService _jwt;
    private readonly IAuditLogService _audit;
    private readonly TimeProvider _clock;

    public ImpersonationService(IImpersonationRepository sessions, IUserRepository users, IUserTokenService userTokens,
        IJwtService jwt, IAuditLogService audit, TimeProvider clock)
    {
        _sessions = sessions;
        _users = users;
        _userTokens = userTokens;
        _jwt = jwt;
        _audit = audit;
        _clock = clock;
    }

    private static ApiErrorException NotAllowed() => new(403, "impersonation_not_allowed",
        "Você não pode entrar como esta pessoa.");

    public async Task<ImpersonationStart> StartAsync(int actorUserId, int targetUserId, string? reason)
    {
        reason = (reason ?? "").Trim();
        if (reason.Length < IImpersonationService.MinReasonLength)
            throw new ApiErrorException(400, "reason_required", "Informe o motivo (pelo menos 5 caracteres).");
        if (reason.Length > IImpersonationService.MaxReasonLength)
            throw new ApiErrorException(400, "reason_too_long", "O motivo pode ter no máximo 500 caracteres.");
        if (actorUserId == targetUserId)
            throw new ApiErrorException(400, "cannot_impersonate_self", "Você não pode entrar como você mesmo.");

        // The database decides roles and institutions: a token can outlive a demotion or a move.
        var actor = await _users.GetByIdAsync(actorUserId);
        if (actor == null || !actor.IsActive) throw NotAllowed();
        var target = await _users.GetByIdAsync(targetUserId)
            ?? throw new ApiErrorException(404, "user_not_found", "Usuário não encontrado.");
        if (!target.IsActive)
            throw new ApiErrorException(409, "user_inactive", "Esta pessoa está com o acesso desativado.");

        var allowed = actor.UserType switch
        {
            UserTypes.SuperAdmin => SuperAdminTargets.Contains(target.UserType),
            UserTypes.Manager => ManagerTargets.Contains(target.UserType)
                                 && actor.UniversityId != null && target.UniversityId == actor.UniversityId,
            _ => false,
        };
        if (!allowed) throw NotAllowed();

        var now = _clock.GetUtcNow().UtcDateTime;
        var expiresAt = now.AddMinutes(IImpersonationService.TokenMinutes);
        var session = await _sessions.AddAsync(new ImpersonationSession
        {
            ImpersonatorUserId = actor.UserId,
            TargetUserId = target.UserId,
            Reason = reason,
            StartedAt = now,
            ExpiresAt = expiresAt,
        });

        var claims = await _userTokens.BuildClaimsAsync(target);
        claims[ImpersonationClaims.ImpersonatorId] = actor.UserId.ToString();
        claims[ImpersonationClaims.ImpersonatorName] = $"{actor.FirstName} {actor.LastName}".Trim();
        claims[ImpersonationClaims.SessionId] = session.Id.ToString();
        var token = _jwt.GenerateToken(target.UserId.ToString(), target.UserType, _userTokens.ScopesFor(target),
            IImpersonationService.TokenMinutes, claims);

        await _audit.LogAsync(actor.UserId, actor.Username, target.UniversityId, "ImpersonationStarted", "User",
            target.UserId, target.Username, new()
            {
                ["Reason"] = (null, reason),
                ["SessionId"] = (null, session.Id),
                ["ExpiresAt"] = (null, expiresAt),
            });

        return new ImpersonationStart(token, expiresAt, target, session.Id);
    }

    public async Task StopAsync(int impersonatorUserId, int targetUserId, int sessionId)
    {
        var session = await _sessions.GetAsync(sessionId);
        if (session == null || session.ImpersonatorUserId != impersonatorUserId || session.TargetUserId != targetUserId)
            throw new ApiErrorException(400, "not_impersonating", "Não há uma sessão de \"Entrar como\" ativa.");

        if (!await _sessions.EndAsync(sessionId, _clock.GetUtcNow().UtcDateTime))
            return; // already ended: nothing to record twice

        var impersonator = await _users.GetByIdAsync(impersonatorUserId);
        var target = await _users.GetByIdAsync(targetUserId);
        await _audit.LogAsync(impersonatorUserId, impersonator?.Username ?? "", target?.UniversityId, "ImpersonationEnded",
            "User", targetUserId, target?.Username, new() { ["SessionId"] = (null, sessionId) });
    }

    public Task<bool> IsSessionActiveAsync(int sessionId)
        => _sessions.IsActiveAsync(sessionId, _clock.GetUtcNow().UtcDateTime);
}
