using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace TutoriaApi.Tests.Integration;

/// <summary>University.AllowProfessorCourseCreation end to end.</summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class CourseCreationSettingTests
{
    private readonly ApiFactory _factory;

    public CourseCreationSettingTests(ApiFactory factory) => _factory = factory;

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task ProfessorCreatesDiscipline_OnlyWhenTheInstitutionAllows()
    {
        var w = _factory.World;
        var professor = Client(w.A.ProfessorToken);
        var manager = Client(w.A.ManagerToken);
        var code = "PROF-" + Guid.NewGuid().ToString("N")[..6];
        var body = new { name = "Disciplina do professor ZZA", code, universityId = w.A.UniversityId };

        // Off by default: refused, exactly as before.
        var refused = await professor.PostAsJsonAsync("/api/courses", body);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        // A professor cannot switch it on; the manager of B cannot switch A's.
        Assert.Equal(HttpStatusCode.Forbidden, (await professor.PutAsJsonAsync(
            $"/api/universities/{w.A.UniversityId}/settings/course-creation", new { allow = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(w.B.ManagerToken).PutAsJsonAsync(
            $"/api/universities/{w.A.UniversityId}/settings/course-creation", new { allow = true })).StatusCode);

        var on = await manager.PutAsJsonAsync($"/api/universities/{w.A.UniversityId}/settings/course-creation", new { allow = true });
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        try
        {
            var university = JsonDocument.Parse(await (await manager.GetAsync($"/api/universities/{w.A.UniversityId}")).Content.ReadAsStringAsync());
            Assert.True(university.RootElement.GetProperty("allowProfessorCourseCreation").GetBoolean());

            var created = await professor.PostAsJsonAsync("/api/courses", body);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var courseId = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();

            // Assigned: it shows on the professor's home.
            var home = await (await professor.GetAsync("/api/staff/home")).Content.ReadAsStringAsync();
            Assert.Contains($"\"id\":{courseId},", home);

            // Never in another institution.
            var elsewhere = await professor.PostAsJsonAsync("/api/courses",
                new { name = "Fora", code = code + "X", universityId = w.B.UniversityId });
            Assert.True(elsewhere.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
        }
        finally
        {
            await manager.PutAsJsonAsync($"/api/universities/{w.A.UniversityId}/settings/course-creation", new { allow = false });
        }
    }
}
