using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace TutoriaApi.Tests.Integration;

/// <summary>
/// Walks every GET/PUT/DELETE endpoint that takes an id of an institution's data (in the path or the
/// query) with institution B's ids and institution A's manager and professor tokens. An endpoint
/// addressed by B's id in its path must answer 403 or 404; no endpoint may answer 2xx with B's data
/// ("ZZB" appears in every name B owns) or fail with 5xx.
/// </summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class CrossTenantSweepTests
{
    private readonly ApiFactory _factory;
    private readonly ITestOutputHelper _output;

    public CrossTenantSweepTests(ApiFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
    }

    /// <summary>Global (not institution-owned) resources and flows that are not staff-token based.</summary>
    private static readonly string[] SkippedPrefixes =
    {
        "api/auth", "api/external", "api/lti/launch", "api/lti/login", "api/lti/jwks", "api/lti/deep-link",
        "api/student-app", "api/ai-models", "api/course-type-models", "api/plans", "api/provider-keys",
        "api/enem", "api/permissions/roles",
    };

    /// <summary>What "{id}" means under each route prefix (longest prefix wins).</summary>
    private static readonly (string Prefix, Func<Institution, int> Id)[] IdByPrefix =
    {
        ("api/universities/{id}/grading-limits", x => x.UniversityId),
        ("api/universities", x => x.UniversityId),
        ("api/assignments", x => x.AssignmentId),
        ("api/calendar-import-jobs", x => x.CalendarJobId),
        ("api/course-events", x => x.CourseEventId),
        ("api/courses", x => x.CourseId),
        ("api/exams", x => x.ExamId),
        ("api/files", x => x.FileId),
        ("api/videos", x => x.FileId),
        ("api/grading-jobs", x => x.GradingJobId),
        ("api/lti/registrations", x => x.LtiRegistrationId),
        ("api/moduleaccesstokens", x => x.TokenId),
        ("api/modules", x => x.ModuleId),
        ("api/professoragents", x => x.AgentId),
        ("api/professors", x => x.ProfessorId),
        ("api/quiz-upload-jobs", x => x.QuizJobId),
        ("api/semesters", x => x.SemesterId),
        ("api/students", x => x.StudentId),
        ("api/users", x => x.ProfessorId),
        ("api/subscriptions", x => x.UniversityId),
    };

    private static int? IdFor(string template, string name, Institution x)
    {
        switch (name.ToLowerInvariant())
        {
            case "courseid": return x.CourseId;
            case "moduleid": return x.ModuleId;
            case "fileid": return x.FileId;
            case "examid": return x.ExamId;
            case "assignmentid": return x.AssignmentId;
            case "studentid": return x.StudentId;
            case "universityid": return x.UniversityId;
            case "userid": return x.ProfessorId;
            case "professorid": return x.ProfessorId;
            case "attemptid": return x.AttemptId;
            case "questionid": return x.QuestionId;
            case "appealid": return x.AppealId;
            case "majorid": return x.MajorId;
            case "keyid": return x.ApiKeyId;
            case "eventid": return x.CourseEventId;
            case "tokenid": return x.TokenId;
            case "semesterid": return x.SemesterId;
            case "jobid":
                return template.Contains("calendar") ? x.CalendarJobId
                    : template.Contains("quiz") ? x.QuizJobId : x.GradingJobId;
            case "id":
                var lower = template.ToLowerInvariant();
                return IdByPrefix
                    .Where(p => lower.StartsWith(p.Prefix.ToLowerInvariant()))
                    .OrderByDescending(p => p.Prefix.Length)
                    .Select(p => (int?)p.Id(x))
                    .FirstOrDefault();
            default:
                return null;
        }
    }

    /// <summary>Bodies that pass model validation, so the access check is what answers.</summary>
    private static readonly Dictionary<string, string> Bodies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["api/users/{id}"] = "{\"firstName\":\"Cross Tenant\"}",
        ["api/users/{id}/password"] = "{\"newPassword\":\"Cr0ss-Tenant-Pass!1\"}",
        ["api/professors/{id}/password"] = "{\"currentPassword\":\"Staff-Passw0rd!\",\"newPassword\":\"Cr0ss-Tenant-Pass!1\"}",
        ["api/exams/{id}/questions/{questionId}"] = "{\"type\":\"open\",\"text\":\"Cross tenant\",\"points\":1}",
        ["api/course-events/{id}"] = "{\"title\":\"Cross\",\"eventType\":\"other\",\"startsAtUtc\":\"2027-01-01T10:00:00Z\"}",
        ["api/assignments/{id}"] = "{\"title\":\"Cross\",\"dueDate\":\"2027-01-01T10:00:00Z\"}",
    };

    /// <summary>
    /// Endpoints that answer an empty shell instead of an error for an id out of reach, by design
    /// (analytics pages render empty). The marker check still applies to them.
    /// </summary>
    private static readonly HashSet<string> EmptyShellByDesign = new(StringComparer.OrdinalIgnoreCase)
    {
        "api/analytics/course-stats/{courseId}/modules",
    };

    private sealed record Probe(string Method, string Template, string Url, bool PathScoped);

    private List<Probe> Probes(Institution target)
    {
        var provider = _factory.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        var probes = new List<Probe>();
        foreach (var d in provider.ApiDescriptionGroups.Items.SelectMany(g => g.Items))
        {
            var method = d.HttpMethod?.ToUpperInvariant();
            if (method is not ("GET" or "PUT" or "DELETE") || d.RelativePath == null) continue;
            var template = d.RelativePath.Split('?')[0];
            if (d.ActionDescriptor.EndpointMetadata.OfType<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().Any()) continue;
            if (SkippedPrefixes.Any(p => template.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;

            var url = template;
            var pathScoped = false;
            var unresolved = false;
            var query = new List<string>();
            foreach (var p in d.ParameterDescriptions)
            {
                var source = p.Source?.Id;
                if (source == "Path")
                {
                    var id = IdFor(template, p.Name, target);
                    if (id == null) { unresolved = true; break; }
                    url = url.Replace("{" + p.Name + "}", id.Value.ToString(), StringComparison.OrdinalIgnoreCase);
                    pathScoped = true;
                }
                else if (source == "Query" && IdFor(template, p.Name, target) is { } qid && p.Name != "id")
                {
                    query.Add($"{p.Name}={qid}");
                }
            }
            if (unresolved || url.Contains('{')) continue;
            if (!pathScoped && query.Count == 0) continue;
            if (query.Count > 0) url += "?" + string.Join("&", query);
            probes.Add(new Probe(method, template, "/" + url, pathScoped && !EmptyShellByDesign.Contains(template)));
        }
        // Reads first, then updates, deletes last (a leaking delete would change what later probes see).
        return probes
            .OrderBy(p => p.Method switch { "GET" => 0, "PUT" => 1, _ => 2 })
            .ThenBy(p => p.Url, StringComparer.Ordinal)
            .ToList();
    }

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task InstitutionAStaff_CannotReachInstitutionBData()
    {
        var world = _factory.World;
        var probes = Probes(world.B);
        Assert.True(probes.Count > 60, $"Only {probes.Count} endpoints found; the sweep lost its coverage");

        var ownerClient = Client(world.B.ManagerToken);
        var failures = new List<string>();
        var inconclusive = new List<string>();
        foreach (var (role, token) in new[]
                 {
                     ("manager", world.A.ManagerToken), ("professor", world.A.ProfessorToken),
                     ("admin-professor", world.A.AdminProfessorToken),
                 })
        {
            var client = Client(token);
            foreach (var probe in probes)
            {
                var request = new HttpRequestMessage(new HttpMethod(probe.Method), probe.Url);
                if (probe.Method == "PUT")
                {
                    // A body that passes validation, else what B's own manager reads back from the same address, else {}.
                    var body = "{}";
                    if (Bodies.TryGetValue(probe.Template, out var known))
                        body = known;
                    else
                    {
                        var read = await ownerClient.GetAsync(probe.Url);
                        if (read.IsSuccessStatusCode) body = await read.Content.ReadAsStringAsync();
                    }
                    request.Content = new StringContent(body.StartsWith('{') ? body : "{}", Encoding.UTF8, "application/json");
                }

                var response = await client.SendAsync(request);
                var status = (int)response.StatusCode;
                var text = await response.Content.ReadAsStringAsync();
                var line = $"{role} {probe.Method} {probe.Url} -> {status}";

                if (status >= 500)
                    failures.Add($"{line} (server error: {Trim(text)})");
                else if (status is >= 200 and < 300 && text.Contains(world.B.Marker))
                    failures.Add($"{line} LEAK: {Trim(text)}");
                else if (status is >= 200 and < 300 && probe.PathScoped)
                    failures.Add($"{line} answered with success for another institution's id: {Trim(text)}");
                else if (status is 400 or 405 or 415)
                    inconclusive.Add(line);
            }
        }

        _output.WriteLine($"{probes.Count} endpoints x 3 roles; {inconclusive.Count} answered 400/405/415 before any access check:");
        foreach (var line in inconclusive) _output.WriteLine("  " + line);
        Assert.True(failures.Count == 0, "Cross-tenant failures:\n" + string.Join("\n", failures));
    }

    private static string Trim(string text) => text.Length > 300 ? text[..300] + "…" : text;

    [Fact]
    public async Task ProfessorAgentFiles_OfAnotherInstitution_AreOutOfReach()
    {
        var world = _factory.World;
        foreach (var token in new[] { world.A.ManagerToken, world.A.ProfessorToken, world.A.AdminProfessorToken })
        {
            var client = Client(token);
            foreach (var url in new[]
                     {
                         $"/api/files/{world.B.AgentFileId}", $"/api/files/{world.B.AgentFileId}/download",
                         $"/api/ProfessorAgents/{world.B.AgentId}/files",
                     })
            {
                var response = await client.GetAsync(url);
                Assert.True((int)response.StatusCode is 403 or 404, $"{url} -> {(int)response.StatusCode}");
            }
        }

        // The owner still sees them.
        var own = await Client(world.B.ManagerToken).GetAsync($"/api/ProfessorAgents/{world.B.AgentId}/files");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Contains("ZZB", await own.Content.ReadAsStringAsync());
    }
}
