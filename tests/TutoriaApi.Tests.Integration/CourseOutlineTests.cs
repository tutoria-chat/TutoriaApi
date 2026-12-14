using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TutoriaApi.Core.Entities;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Tests.Integration;

/// <summary>
/// The course outline end to end on PostgreSQL: module order, course-wide assistant instructions, task placement in
/// a module and per-file reprocessing, inside one institution and across institutions. Works on its own discipline so
/// the shared world other tests count stays as seeded.
/// </summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class CourseOutlineTests
{
    private readonly ApiFactory _factory;

    public CourseOutlineTests(ApiFactory factory) => _factory = factory;

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    /// <summary>A fresh discipline of A (the professor of A is NOT assigned to it) with three modules made through the API.</summary>
    private async Task<(int CourseId, int[] ModuleIds)> NewCourseWithModulesAsync(HttpClient manager)
    {
        var w = _factory.World;
        var code = "OUT-" + Guid.NewGuid().ToString("N")[..6];
        var created = await manager.PostAsJsonAsync("/api/courses", new { name = "Esboço ZZA " + code, code, universityId = w.A.UniversityId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var courseId = (await Json(created)).GetProperty("id").GetInt32();

        var ids = new List<int>();
        foreach (var (name, prompt) in new[] { ("Charlie", "Próprias C"), ("Alfa", ""), ("Bravo", "Próprias B") })
        {
            var module = await manager.PostAsJsonAsync("/api/modules",
                new { name, code = name[..3].ToUpperInvariant(), courseId, systemPrompt = prompt });
            Assert.Equal(HttpStatusCode.Created, module.StatusCode);
            var json = await Json(module);
            Assert.Equal(ids.Count, json.GetProperty("position").GetInt32());
            ids.Add(json.GetProperty("id").GetInt32());
        }
        return (courseId, ids.ToArray());
    }

    [Fact]
    public async Task ModuleOrder_ReorderAndListEverywhere()
    {
        var w = _factory.World;
        var manager = Client(w.A.ManagerToken);
        var (courseId, ids) = await NewCourseWithModulesAsync(manager);

        // Creation order = outline order until someone moves them.
        var list = await Json(await manager.GetAsync($"/api/modules?courseId={courseId}"));
        Assert.Equal(ids, list.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetInt32()));

        var reversed = ids.Reverse().ToArray();
        var put = await manager.PutAsJsonAsync($"/api/courses/{courseId}/modules/order", new { moduleIds = reversed });
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        var detail = await Json(await manager.GetAsync($"/api/courses/{courseId}"));
        var outline = detail.GetProperty("modules").EnumerateArray().ToList();
        Assert.Equal(reversed, outline.Select(m => m.GetProperty("id").GetInt32()));
        Assert.Equal(new[] { 0, 1, 2 }, outline.Select(m => m.GetProperty("position").GetInt32()));
        list = await Json(await manager.GetAsync($"/api/modules?courseId={courseId}"));
        Assert.Equal(reversed, list.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetInt32()));

        // Audit-logged.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "ReorderModules" && a.EntityId == courseId));
        }

        // Not exactly the course's modules: missing one, duplicate, another institution's module.
        foreach (var bad in new[] { "[" + ids[0] + "," + ids[1] + "]", $"[{ids[0]},{ids[0]},{ids[1]}]", $"[{ids[0]},{ids[1]},{w.B.ModuleId}]", "null" })
        {
            var refused = await manager.PutAsync($"/api/courses/{courseId}/modules/order", Body("{\"moduleIds\":" + bad + "}"));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_module_order", (await Json(refused)).GetProperty("code").GetString());
        }

        // A deleted module leaves the outline: the order is then the two that remain.
        Assert.Equal(HttpStatusCode.OK, (await manager.DeleteAsync($"/api/modules/{ids[1]}")).StatusCode);
        var two = await manager.PutAsJsonAsync($"/api/courses/{courseId}/modules/order", new { moduleIds = new[] { ids[0], ids[2] } });
        Assert.Equal(HttpStatusCode.NoContent, two.StatusCode);
    }

    [Fact]
    public async Task OutOfReach_ProfessorNotAssigned_AndOtherInstitution()
    {
        var w = _factory.World;
        var (courseId, ids) = await NewCourseWithModulesAsync(Client(w.A.ManagerToken));

        // The professor of A is not assigned to this discipline: ICourseAccessService says no.
        var professor = Client(w.A.ProfessorToken);
        var order = await professor.PutAsJsonAsync($"/api/courses/{courseId}/modules/order", new { moduleIds = ids });
        Assert.Equal(HttpStatusCode.Forbidden, order.StatusCode);
        Assert.Equal("forbidden", (await Json(order)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await professor.GetAsync($"/api/courses/{courseId}/assistant")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await professor.PutAsJsonAsync($"/api/courses/{courseId}/assistant", new { instructions = "x" })).StatusCode);

        // B's staff on A's discipline.
        var other = Client(w.B.ManagerToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"/api/courses/{courseId}/modules/order", new { moduleIds = ids })).StatusCode);
        var read = await other.GetAsync($"/api/courses/{courseId}/assistant");
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.DoesNotContain("Próprias", await read.Content.ReadAsStringAsync());

        // POST is not part of the sweep: reprocessing another institution's file.
        foreach (var token in new[] { w.A.ManagerToken, w.A.ProfessorToken, w.A.AdminProfessorToken })
        {
            var response = await Client(token).PostAsync($"/api/files/{w.B.FileId}/reprocess", null);
            Assert.True((int)response.StatusCode is 403 or 404, $"reprocess B's file -> {(int)response.StatusCode}");
        }
        var agentFile = await Client(w.B.ManagerToken).PostAsync($"/api/files/{w.B.AgentFileId}/reprocess", null);
        Assert.Equal(HttpStatusCode.NotFound, agentFile.StatusCode);
    }

    [Fact]
    public async Task Assistant_CourseDefault_AndModuleOverride()
    {
        var w = _factory.World;
        var manager = Client(w.A.ManagerToken);
        var (courseId, ids) = await NewCourseWithModulesAsync(manager);

        var initial = await Json(await manager.GetAsync($"/api/courses/{courseId}/assistant"));
        Assert.Equal(courseId, initial.GetProperty("courseId").GetInt32());
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("instructions").ValueKind);
        var modules = initial.GetProperty("modules").EnumerateArray().ToList();
        Assert.Equal(ids, modules.Select(m => m.GetProperty("id").GetInt32()));
        Assert.False(modules[0].GetProperty("usesCourseDefault").GetBoolean());
        Assert.True(modules[1].GetProperty("usesCourseDefault").GetBoolean());
        Assert.Equal("pt-br", modules[1].GetProperty("tutorLanguage").GetString());

        var set = await manager.PutAsJsonAsync($"/api/courses/{courseId}/assistant", new { instructions = "  Seja breve.  " });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal("Seja breve.", (await Json(set)).GetProperty("instructions").GetString());
        var detail = await Json(await manager.GetAsync($"/api/courses/{courseId}"));
        Assert.Equal("Seja breve.", detail.GetProperty("assistantInstructions").GetString());

        // A module cleared with "" follows the course default.
        var cleared = await manager.PutAsJsonAsync($"/api/modules/{ids[0]}", new { systemPrompt = "" });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Equal("", (await Json(cleared)).GetProperty("systemPrompt").GetString());
        var after = await Json(await manager.GetAsync($"/api/courses/{courseId}/assistant"));
        Assert.True(after.GetProperty("modules")[0].GetProperty("usesCourseDefault").GetBoolean());

        // Clearing the course default.
        var clear = await manager.PutAsJsonAsync($"/api/courses/{courseId}/assistant", new { instructions = (string?)null });
        Assert.Equal(JsonValueKind.Null, (await Json(clear)).GetProperty("instructions").ValueKind);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "UpdateAssistantInstructions" && a.EntityId == courseId));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "Module" && a.EntityId == ids[0] && a.Action == "Update"));
    }

    [Fact]
    public async Task Tasks_PlacedInAModule()
    {
        var w = _factory.World;
        var manager = Client(w.A.ManagerToken);
        var (courseId, ids) = await NewCourseWithModulesAsync(manager);

        int taskId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
            var task = new Assignment
            {
                CourseId = courseId, Title = "Tarefa ZZA esboço", DueDate = DateTime.UtcNow.AddDays(5), S3Key = "it/esboco.pdf",
                OriginalFileName = "esboco.pdf", ContentType = "application/pdf", CreatedByUserId = w.A.ProfessorId,
            };
            db.Assignments.Add(task);
            await db.SaveChangesAsync();
            taskId = task.Id;
        }

        const string baseBody = "\"title\":\"Tarefa ZZA esboço\",\"dueDate\":\"2027-03-01T10:00:00Z\"";
        var placed = await manager.PutAsync($"/api/assignments/{taskId}", Body("{" + baseBody + $",\"moduleId\":{ids[2]}}}"));
        Assert.Equal(HttpStatusCode.OK, placed.StatusCode);
        var placedJson = await Json(placed);
        Assert.Equal(ids[2], placedJson.GetProperty("moduleId").GetInt32());
        Assert.Contains("Bravo", placedJson.GetProperty("moduleName").GetString());

        // Filter by module.
        var inModule = await Json(await manager.GetAsync($"/api/assignments?courseId={courseId}&moduleId={ids[2]}"));
        Assert.Equal(1, inModule.GetProperty("total").GetInt32());
        var elsewhere = await Json(await manager.GetAsync($"/api/assignments?courseId={courseId}&moduleId={ids[0]}"));
        Assert.Equal(0, elsewhere.GetProperty("total").GetInt32());

        // An older client that does not send moduleId keeps the placement.
        var kept = await Json(await manager.PutAsync($"/api/assignments/{taskId}", Body("{" + baseBody + "}")));
        Assert.Equal(ids[2], kept.GetProperty("moduleId").GetInt32());

        // A module of another discipline (here: of another institution) is refused.
        var refused = await manager.PutAsync($"/api/assignments/{taskId}", Body("{" + baseBody + $",\"moduleId\":{w.B.ModuleId}}}"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("module_not_in_course", (await Json(refused)).GetProperty("code").GetString());

        // Create refuses it before any upload.
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(courseId.ToString()), "CourseId");
            form.Add(new StringContent("Nova ZZA"), "Title");
            form.Add(new StringContent("2027-03-01T10:00:00Z"), "DueDate");
            form.Add(new StringContent(w.A.ModuleId.ToString()), "ModuleId"); // module of another discipline of A
            var file = new ByteArrayContent([1, 2, 3]);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(file, "File", "t.pdf");
            var create = await manager.PostAsync("/api/assignments", form);
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            Assert.Equal("module_not_in_course", (await Json(create)).GetProperty("code").GetString());
        }

        // Deleting the module un-places the task; the course still owns it.
        Assert.Equal(HttpStatusCode.OK, (await manager.DeleteAsync($"/api/modules/{ids[2]}")).StatusCode);
        var unplaced = await Json(await manager.GetAsync($"/api/assignments/{taskId}"));
        Assert.Equal(JsonValueKind.Null, unplaced.GetProperty("moduleId").ValueKind);
        Assert.Equal(courseId, unplaced.GetProperty("courseId").GetInt32());

        // null clears explicitly.
        await manager.PutAsync($"/api/assignments/{taskId}", Body("{" + baseBody + $",\"moduleId\":{ids[0]}}}"));
        var nulled = await Json(await manager.PutAsync($"/api/assignments/{taskId}", Body("{" + baseBody + ",\"moduleId\":null}")));
        Assert.Equal(JsonValueKind.Null, nulled.GetProperty("moduleId").ValueKind);
    }

    [Fact]
    public async Task Reprocess_OwnFile_PassesAccess_AndNeverLeavesTheStatusChangedWhenNotQueued()
    {
        var w = _factory.World;
        // No job queue is configured in these tests: access passes, the queue refuses, nothing changes.
        var response = await Client(w.A.ManagerToken).PostAsync($"/api/files/{w.A.FileId}/reprocess", null);
        if (response.StatusCode == HttpStatusCode.OK)
        {
            Assert.Equal("pending", (await Json(response)).GetProperty("processingStatus").GetString());
            return;
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("reprocess_unavailable", (await Json(response)).GetProperty("code").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
        var file = await db.Files.AsNoTracking().SingleAsync(f => f.Id == w.A.FileId);
        Assert.NotEqual("pending", file.ProcessingStatus ?? "unset");
    }
}
