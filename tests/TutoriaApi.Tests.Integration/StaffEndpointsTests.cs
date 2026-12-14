using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace TutoriaApi.Tests.Integration;

/// <summary>api/staff/home and api/staff/corrections on a real PostgreSQL, per role and across institutions.</summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class StaffEndpointsTests
{
    private readonly ApiFactory _factory;

    public StaffEndpointsTests(ApiFactory factory) => _factory = factory;

    private async Task<(HttpStatusCode Status, JsonElement Body, string Text)> GetAsync(string token, string url)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.GetAsync(url);
        var text = await response.Content.ReadAsStringAsync();
        var body = text.Length > 0 && (text[0] == '{' || text[0] == '[') ? JsonDocument.Parse(text).RootElement.Clone() : default;
        return (response.StatusCode, body, text);
    }

    [Fact]
    public async Task Home_Manager_SeesOwnInstitutionOnly()
    {
        var w = _factory.World;
        var (status, body, text) = await GetAsync(w.A.ManagerToken, "/api/staff/home");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("ZZB", text);
        // Other tests may add disciplines to A; the seeded one is checked.
        var course = body.GetProperty("courses").EnumerateArray().Single(c => c.GetProperty("id").GetInt32() == w.A.CourseId);
        Assert.Equal(1, course.GetProperty("modulesCount").GetInt32());
        Assert.Equal(1, course.GetProperty("studentsCount").GetInt32());
        Assert.Equal(1, course.GetProperty("filesCount").GetInt32());
        Assert.True(course.GetProperty("activeKeysCount").GetInt32() >= 1); // other tests may add keys
        Assert.True(course.GetProperty("hasAssistantInstructions").GetBoolean());
        Assert.Equal(2, course.GetProperty("pendingReviews").GetInt32());
        Assert.Equal("exam_opens", course.GetProperty("nextDeadline").GetProperty("kind").GetString());
        Assert.True(course.GetProperty("setup").GetProperty("hasAccess").GetBoolean());

        Assert.Equal(2, body.GetProperty("pendingReviewsTotal").GetInt32());
        var kinds = body.GetProperty("upcoming").EnumerateArray().Select(u => u.GetProperty("kind").GetString()).ToList();
        Assert.Equal(new[] { "exam_opens", "exam_closes", "assignment", "event" }, kinds);
    }

    [Fact]
    public async Task Home_RequestedOtherInstitution_IsIgnoredForStaff()
    {
        var w = _factory.World;
        var (status, _, text) = await GetAsync(w.A.ManagerToken, $"/api/staff/home?universityId={w.B.UniversityId}");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("ZZB", text);
        Assert.Contains("ZZA", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Home_Professors_SeeTheirCourses(bool institutionAdmin)
    {
        var w = _factory.World;
        var (status, body, text) = await GetAsync(institutionAdmin ? w.A.AdminProfessorToken : w.A.ProfessorToken, "/api/staff/home");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("ZZB", text);
        Assert.Contains(body.GetProperty("courses").EnumerateArray(), c => c.GetProperty("id").GetInt32() == w.A.CourseId);
    }

    [Fact]
    public async Task Home_SuperAdmin_NeedsAnInstitution()
    {
        var w = _factory.World;
        var (_, empty, _) = await GetAsync(w.SuperAdminToken, "/api/staff/home");
        Assert.Empty(empty.GetProperty("courses").EnumerateArray());

        var (status, body, text) = await GetAsync(w.SuperAdminToken, $"/api/staff/home?universityId={w.B.UniversityId}");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("ZZB", text);
        Assert.DoesNotContain("ZZA", text);
        Assert.Single(body.GetProperty("courses").EnumerateArray());
    }

    [Fact]
    public async Task Corrections_Inbox_OldestFirstWithCounts()
    {
        var w = _factory.World;
        var (status, body, text) = await GetAsync(w.A.ManagerToken, "/api/staff/corrections");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("ZZB", text);
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        Assert.Equal(1, body.GetProperty("counts").GetProperty("examAttempts").GetInt32());
        Assert.Equal(1, body.GetProperty("counts").GetProperty("appeals").GetInt32());
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("exam_attempt", items[0].GetProperty("kind").GetString());
        Assert.Equal("appeal", items[1].GetProperty("kind").GetString());
        Assert.Equal(w.A.AppealId, items[1].GetProperty("appealId").GetInt32());
        Assert.Equal("ZZA-student", items[0].GetProperty("matricula").GetString());
        Assert.Equal(1, items[0].GetProperty("questionCount").GetInt32());

        var (_, appeals, _) = await GetAsync(w.A.ManagerToken, $"/api/staff/corrections?kind=appeal&courseId={w.A.CourseId}");
        Assert.Equal(1, appeals.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Corrections_CourseOfOtherInstitution_IsRefused()
    {
        var w = _factory.World;
        foreach (var token in new[] { w.A.ManagerToken, w.A.ProfessorToken, w.A.AdminProfessorToken })
        {
            var (status, _, text) = await GetAsync(token, $"/api/staff/corrections?courseId={w.B.CourseId}");
            Assert.True(status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, $"{status}: {text}");
        }
    }

    [Fact]
    public async Task Corrections_InvalidKind_Is400WithCode()
    {
        var (status, body, _) = await GetAsync(_factory.World.A.ManagerToken, "/api/staff/corrections?kind=quiz");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_kind", body.GetProperty("code").GetString());
    }
}
