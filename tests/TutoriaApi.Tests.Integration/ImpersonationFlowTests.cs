using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Tests.Integration;

/// <summary>"Entrar como" through the real pipeline: rules, blocked actions, audit, stop.</summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class ImpersonationFlowTests
{
    private readonly ApiFactory _factory;

    public ImpersonationFlowTests(ApiFactory factory) => _factory = factory;

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task<int> NewStaffAsync(string type)
    {
        using var scope = _factory.Services.CreateScope();
        return (await TwoInstitutions.AddStaffAsync(scope.ServiceProvider.GetRequiredService<TutoriaDbContext>(),
            _factory.World.A, type)).UserId;
    }

    [Fact]
    public async Task Manager_ActsAsProfessor_WithLimits_AuditAndStop()
    {
        var w = _factory.World;
        var manager = Client(w.A.ManagerToken);
        var targetId = await NewStaffAsync("professor");

        Assert.Equal(HttpStatusCode.BadRequest,
            (await manager.PostAsJsonAsync("/api/auth/impersonate", new { userId = targetId, reason = "abc" })).StatusCode);

        var started = await manager.PostAsJsonAsync("/api/auth/impersonate", new { userId = targetId, reason = "Conferir o chamado 123" });
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var body = await Json(started);
        Assert.False(body.TryGetProperty("refreshToken", out _));
        Assert.Equal(targetId, body.GetProperty("user").GetProperty("userId").GetInt32());
        var token = body.GetProperty("accessToken").GetString()!;
        var asProfessor = Client(token);

        var me = await Json(await asProfessor.GetAsync("/api/auth/me"));
        Assert.Equal(targetId, me.GetProperty("userId").GetInt32());
        Assert.Equal(w.A.ManagerId, me.GetProperty("impersonator").GetProperty("id").GetInt32());
        Assert.Contains("Gestora", me.GetProperty("impersonator").GetProperty("name").GetString());
        var plainMe = await Json(await manager.GetAsync("/api/auth/me"));
        Assert.Equal(JsonValueKind.Null, plainMe.GetProperty("impersonator").ValueKind);

        // Blocked while impersonating.
        await AssertBlockedAsync(asProfessor, new (string, string, object?)[]
        {
            ("PUT", "/api/auth/me/password", new { currentPassword = "x", newPassword = "Outra-Senha-123!" }),
            ("PUT", "/api/auth/me", new { email = "outro@zza.test" }),
            ("GET", "/api/auth/mfa/status", null),
            ("POST", "/api/auth/mfa/setup", null),
            ("POST", "/api/auth/impersonate", new { userId = w.A.ProfessorId, reason = "de novo aqui" }),
            ("POST", "/api/auth/switch-university", new { universityId = w.A.UniversityId }),
            ("PUT", $"/api/professors/{targetId}/password", new { currentPassword = "x", newPassword = "Outra-Senha-123!" }),
        });

        // The start is in the audit trail with the reason, by the real person.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
            var startedLog = await db.AuditLogs.OrderByDescending(a => a.Id)
                .FirstAsync(a => a.Action == "ImpersonationStarted" && a.EntityId == targetId);
            Assert.Equal(w.A.ManagerId, startedLog.UserId);
            Assert.Contains("Conferir o chamado 123", startedLog.Changes);
        }

        var stop = await asProfessor.PostAsync("/api/auth/impersonate/stop", null);
        Assert.Equal(HttpStatusCode.NoContent, stop.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await asProfessor.GetAsync("/api/auth/me")).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
            var ended = await db.AuditLogs.OrderByDescending(a => a.Id)
                .FirstAsync(a => a.Action == "ImpersonationEnded" && a.EntityId == targetId);
            Assert.Equal(w.A.ManagerId, ended.UserId);
            Assert.Equal(w.A.ManagerId, ended.ImpersonatorUserId);
        }
    }

    private static async Task AssertBlockedAsync(HttpClient client, IEnumerable<(string Method, string Url, object? Payload)> calls)
    {
        foreach (var (method, url, payload) in calls)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (payload != null) request.Content = JsonContent.Create(payload);
            var response = await client.SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {url} -> {(int)response.StatusCode}");
            Assert.Equal("not_during_impersonation", (await Json(response)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task SuperAdminAsManager_AdminActionsBlocked()
    {
        var w = _factory.World;
        var managerId = await NewStaffAsync("manager");
        var token = (await Json(await Client(w.SuperAdminToken).PostAsJsonAsync("/api/auth/impersonate",
            new { userId = managerId, reason = "suporte ao gestor" }))).GetProperty("accessToken").GetString()!;

        await AssertBlockedAsync(Client(token), new (string, string, object?)[]
        {
            ("POST", $"/api/universities/{w.A.UniversityId}/api-keys", new { name = "x" }),
            ("PUT", $"/api/users/{w.A.StudentId}/password", new { newPassword = "Outra-Senha-123!" }),
            ("DELETE", $"/api/professors/{w.A.ProfessorId}", null),
            ("DELETE", $"/api/students/{w.A.StudentId}", null),
            ("POST", "/api/auth/impersonate", new { userId = w.A.ProfessorId, reason = "de novo aqui" }),
        });

        // Not blocked: ordinary reads.
        Assert.Equal(HttpStatusCode.OK, (await Client(token).GetAsync("/api/staff/home")).StatusCode);
    }

    [Fact]
    public async Task AuditEntriesWrittenUnderImpersonation_RecordTheImpersonator()
    {
        var w = _factory.World;
        var targetId = await NewStaffAsync("tutor");
        var token = (await Json(await Client(w.SuperAdminToken).PostAsJsonAsync("/api/auth/impersonate",
            new { userId = targetId, reason = "testar a visão do tutor" }))).GetProperty("accessToken").GetString()!;

        // A tutor action that writes an audit entry: create an access key on A's module.
        var created = await Client(token).PostAsJsonAsync("/api/ModuleAccessTokens",
            new { moduleId = w.A.ModuleId, name = "Chave criada como tutor" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
        var log = await db.AuditLogs.OrderByDescending(a => a.Id)
            .FirstAsync(a => a.EntityType == "ModuleAccessToken" && a.EntityName == "Chave criada como tutor");
        Assert.Equal(targetId, log.UserId);
        Assert.Equal(w.SuperAdminId, log.ImpersonatorUserId);
    }

    [Fact]
    public async Task Refusals()
    {
        var w = _factory.World;
        var manager = Client(w.A.ManagerToken);
        foreach (var target in new[] { w.B.ProfessorId, w.A.StudentId, w.A.ManagerId, w.SuperAdminId })
        {
            var response = await manager.PostAsJsonAsync("/api/auth/impersonate", new { userId = target, reason = "motivo qualquer" });
            Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest,
                $"target {target} -> {(int)response.StatusCode}");
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await Client(w.A.ProfessorToken).PostAsJsonAsync("/api/auth/impersonate",
            new { userId = w.A.AdminProfessorId, reason = "motivo qualquer" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsync("/api/auth/impersonate/stop", null)).StatusCode);
    }
}
