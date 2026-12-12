using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Infrastructure.Tenancy;

/// <summary>
/// Resolves the institution from the signed-in user's token ("UniversityId" claim) and lets
/// trusted code switch or lift it for a bounded scope. See <see cref="ITenantContext"/>.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<TenantContext> _logger;
    private readonly Stack<Frame> _frames = new();

    private readonly record struct Frame(int? UniversityId, bool Elevated);

    public TenantContext(IHttpContextAccessor httpContextAccessor, ILogger<TenantContext> logger)
    {
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    public int? UniversityId => _frames.Count > 0 ? _frames.Peek().UniversityId : UniversityFromClaims();

    public bool IsElevated => _frames.Count > 0 && _frames.Peek().Elevated;

    public bool IsResolved => IsElevated || UniversityId.HasValue;

    public IDisposable Use(int universityId)
    {
        if (universityId <= 0)
            throw new ArgumentOutOfRangeException(nameof(universityId), "A real institution id is required");

        var caller = SignedInUser();
        if (caller != null && !IsSuperAdmin(caller))
        {
            var own = UniversityFromClaims();
            if (own != universityId)
            {
                _logger.LogWarning(
                    "Tenant switch refused: user {UserId} of institution {Own} asked for institution {Requested}",
                    caller.FindFirst(ClaimTypes.NameIdentifier)?.Value, own, universityId);
                throw new TenantViolationException("Access denied: resource belongs to a different institution");
            }
        }

        _frames.Push(new Frame(universityId, false));
        return new Scope(this);
    }

    public IDisposable Elevate(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A reason is required to work across institutions", nameof(reason));

        var caller = SignedInUser();
        if (caller != null && !IsSuperAdmin(caller))
        {
            _logger.LogWarning(
                "Tenant elevation refused for user {UserId}: {Reason}",
                caller.FindFirst(ClaimTypes.NameIdentifier)?.Value, reason);
            throw new TenantViolationException("Access denied: cross-institution access is not allowed");
        }

        _logger.LogInformation(
            "Tenant elevation by {Actor}: {Reason}",
            caller?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "system", reason);
        _frames.Push(new Frame(null, true));
        return new Scope(this);
    }

    private ClaimsPrincipal? SignedInUser()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        return user?.Identity?.IsAuthenticated == true ? user : null;
    }

    private static bool IsSuperAdmin(ClaimsPrincipal user)
        => user.FindFirst(ClaimTypes.Role)?.Value == UserTypes.SuperAdmin;

    private int? UniversityFromClaims()
    {
        var value = SignedInUser()?.FindFirst("UniversityId")?.Value;
        return int.TryParse(value, out var id) && id > 0 ? id : null;
    }

    private sealed class Scope : IDisposable
    {
        private readonly TenantContext _owner;
        private bool _disposed;

        public Scope(TenantContext owner) => _owner = owner;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_owner._frames.Count > 0) _owner._frames.Pop();
        }
    }
}
