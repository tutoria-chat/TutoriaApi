using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using TutoriaApi.Web.API.Auth;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class ImpersonationServiceTests
{
    private readonly Mock<IImpersonationRepository> _sessions = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Mock<IPermissionService> _permissions = new();
    private readonly ImpersonationService _service;
    private readonly JwtService _jwt;

    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public ImpersonationServiceTests()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "unit-test-secret-key-that-is-long-enough-123456",
            ["Jwt:Issuer"] = "TutoriaAuthApi",
            ["Jwt:Audience"] = "TutoriaApi",
        }).Build();
        _jwt = new JwtService(config, Mock.Of<ILogger<JwtService>>());
        _permissions.Setup(p => p.GetUserEffectivePermissionsAsync(It.IsAny<int>(), It.IsAny<string>()))
            .ReturnsAsync(new List<Permission>());
        _sessions.Setup(s => s.AddAsync(It.IsAny<ImpersonationSession>()))
            .ReturnsAsync((ImpersonationSession s) => { s.Id = 42; return s; });
        _service = new ImpersonationService(_sessions.Object, _users.Object, new UserTokenService(_jwt, _permissions.Object),
            _jwt, _audit.Object, new FixedClock());

        Add(1, UserTypes.SuperAdmin, null);
        Add(2, UserTypes.Manager, 10);
        Add(3, UserTypes.Professor, 10);
        Add(4, UserTypes.Professor, 20);
        Add(5, UserTypes.Student, 10);
        Add(6, UserTypes.Manager, 20);
        Add(7, UserTypes.SuperAdmin, null);
        Add(8, UserTypes.Tutor, 10);
        Add(9, UserTypes.PlatformCoordinator, 10);
        Add(11, UserTypes.Professor, 10, active: false);
        Add(12, UserTypes.Manager, 10);
    }

    private void Add(int id, string type, int? universityId, bool active = true)
        => _users.Setup(u => u.GetByIdAsync(id)).ReturnsAsync(new User
        {
            UserId = id, Username = $"u{id}", Email = $"u{id}@t.com", FirstName = "Nome", LastName = $"{id}",
            UserType = type, UniversityId = universityId, IsActive = active,
        });

    private static async Task<ApiErrorException> Fails(Func<Task> action) => await Assert.ThrowsAsync<ApiErrorException>(action);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ab  ")]
    public async Task Start_ReasonTooShort_400(string? reason)
    {
        var ex = await Fails(() => _service.StartAsync(1, 3, reason));
        Assert.Equal(400, ex.Status);
        Assert.Equal("reason_required", ex.Code);
    }

    [Fact]
    public async Task Start_Self_Refused()
    {
        Assert.Equal("cannot_impersonate_self", (await Fails(() => _service.StartAsync(2, 2, "suporte ao chamado"))).Code);
    }

    [Theory]
    [InlineData(1, 2)] // super admin → manager
    [InlineData(1, 4)] // super admin → professor of any institution
    [InlineData(1, 8)]
    [InlineData(2, 3)] // manager → professor of the same institution
    [InlineData(2, 8)] // manager → tutor
    [InlineData(2, 9)] // manager → platform coordinator
    public async Task Start_Allowed(int actor, int target)
    {
        var started = await _service.StartAsync(actor, target, "  conferir a tela de notas  ");

        Assert.Equal(target, started.User.UserId);
        Assert.Equal(Now.UtcDateTime.AddMinutes(60), started.ExpiresAt);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(started.AccessToken);
        Assert.Equal(target.ToString(), jwt.Subject);
        Assert.Equal(actor.ToString(), jwt.Claims.Single(c => c.Type == ImpersonationClaims.ImpersonatorId).Value);
        Assert.Equal($"Nome {actor}", jwt.Claims.Single(c => c.Type == ImpersonationClaims.ImpersonatorName).Value);
        Assert.Equal("42", jwt.Claims.Single(c => c.Type == ImpersonationClaims.SessionId).Value);
        Assert.DoesNotContain(jwt.Claims, c => c.Type == "token_type");
        Assert.InRange((jwt.ValidTo - DateTime.UtcNow).TotalMinutes, 59, 60.1);
        _sessions.Verify(s => s.AddAsync(It.Is<ImpersonationSession>(x =>
            x.ImpersonatorUserId == actor && x.TargetUserId == target && x.Reason == "conferir a tela de notas")), Times.Once);
        _audit.Verify(a => a.LogAsync(actor, $"u{actor}", It.IsAny<int?>(), "ImpersonationStarted", "User", target, $"u{target}",
            It.Is<Dictionary<string, (object?, object?)>>(d => Equals(d["Reason"].Item2, "conferir a tela de notas"))), Times.Once);
    }

    [Theory]
    [InlineData(1, 7)]  // super admin → super admin
    [InlineData(1, 5)]  // never students
    [InlineData(2, 4)]  // manager → professor of another institution
    [InlineData(2, 12)] // manager → manager
    [InlineData(2, 5)]  // manager → student
    [InlineData(2, 1)]  // manager → super admin
    [InlineData(3, 8)]  // professor → anyone
    [InlineData(8, 3)]  // tutor → anyone
    [InlineData(6, 3)]  // manager of another institution
    public async Task Start_Refused(int actor, int target)
    {
        var ex = await Fails(() => _service.StartAsync(actor, target, "motivo valido"));
        Assert.Equal(403, ex.Status);
        Assert.Equal("impersonation_not_allowed", ex.Code);
        _sessions.Verify(s => s.AddAsync(It.IsAny<ImpersonationSession>()), Times.Never);
        _audit.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Start_InactiveTarget_409()
    {
        Assert.Equal(409, (await Fails(() => _service.StartAsync(1, 11, "motivo valido"))).Status);
    }

    [Fact]
    public async Task Start_UnknownTarget_404()
    {
        Assert.Equal(404, (await Fails(() => _service.StartAsync(1, 999, "motivo valido"))).Status);
    }

    [Fact]
    public async Task Stop_EndsAndAuditsOnce()
    {
        _sessions.Setup(s => s.GetAsync(42)).ReturnsAsync(new ImpersonationSession
        {
            Id = 42, ImpersonatorUserId = 2, TargetUserId = 3, Reason = "x",
        });
        _sessions.SetupSequence(s => s.EndAsync(42, Now.UtcDateTime)).ReturnsAsync(true).ReturnsAsync(false);

        await _service.StopAsync(2, 3, 42);
        await _service.StopAsync(2, 3, 42);

        _audit.Verify(a => a.LogAsync(2, "u2", 10, "ImpersonationEnded", "User", 3, "u3",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task Stop_SessionOfSomeoneElse_400()
    {
        _sessions.Setup(s => s.GetAsync(42)).ReturnsAsync(new ImpersonationSession
        {
            Id = 42, ImpersonatorUserId = 1, TargetUserId = 3, Reason = "x",
        });
        Assert.Equal("not_impersonating", (await Fails(() => _service.StopAsync(2, 3, 42))).Code);
    }

    [Fact]
    public async Task IsSessionActive_AsksTheRepositoryWithNow()
    {
        _sessions.Setup(s => s.IsActiveAsync(42, Now.UtcDateTime)).ReturnsAsync(true);
        Assert.True(await _service.IsSessionActiveAsync(42));
    }

    // ─── the guard on sensitive endpoints ───────────────────────────────

    private static ActionExecutingContext Context(params Claim[] claims)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        return new ActionExecutingContext(action, new List<IFilterMetadata>(), new Dictionary<string, object?>(), new object());
    }

    [Fact]
    public void Guard_ImpersonatedRequest_403WithCode()
    {
        var context = Context(new Claim(ImpersonationClaims.ImpersonatorId, "1"));
        new NotDuringImpersonationAttribute().OnActionExecuting(context);
        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(403, result.StatusCode);
        Assert.Contains("not_during_impersonation", System.Text.Json.JsonSerializer.Serialize(result.Value));
    }

    [Fact]
    public void Guard_NormalRequest_PassesThrough()
    {
        var context = Context(new Claim(ClaimTypes.NameIdentifier, "1"));
        new NotDuringImpersonationAttribute().OnActionExecuting(context);
        Assert.Null(context.Result);
    }

    // ─── audit entries record the impersonator ──────────────────────────

    [Fact]
    public async Task AuditLog_UnderImpersonation_RecordsTheRealPerson()
    {
        var repo = new Mock<IAuditLogRepository>();
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ImpersonationClaims.ImpersonatorId, "2") }, "test")),
            },
        };
        var service = new AuditLogService(repo.Object, _users.Object, Mock.Of<ILogger<AuditLogService>>(), accessor);

        await service.LogAsync(3, "u3", 10, "Update", "Course", 5, "Bio");

        repo.Verify(r => r.AddAsync(It.Is<AuditLog>(a => a.UserId == 3 && a.ImpersonatorUserId == 2)), Times.Once);
    }

    [Fact]
    public async Task AuditLog_NormalRequest_NoImpersonator()
    {
        var repo = new Mock<IAuditLogRepository>();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var service = new AuditLogService(repo.Object, _users.Object, Mock.Of<ILogger<AuditLogService>>(), accessor);

        await service.LogAsync(3, "u3", 10, "Update", "Course", 5, "Bio");

        repo.Verify(r => r.AddAsync(It.Is<AuditLog>(a => a.ImpersonatorUserId == null)), Times.Once);
    }
}
