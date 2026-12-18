using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace TutoriaApi.Tests.Integration;

/// <summary>Calculadora and contracts on a real PostgreSQL: sequence numbers, jsonb, the one-active index, roles.</summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class PricingFlowTests
{
    private readonly ApiFactory _factory;

    public PricingFlowTests(ApiFactory factory) => _factory = factory;

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> Body(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static readonly object Reference = new { chatOnlyStudents = 7400, bothStudents = 600, lengthMonths = 12 };

    [Fact]
    public async Task Calculadora_IsSuperAdminOnly_AndHidesInternalsByDefault()
    {
        var w = _factory.World;
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(w.A.ManagerToken).GetAsync("/api/pricing/catalog")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Client(w.A.ManagerToken).PostAsJsonAsync("/api/pricing/simulate", Reference)).StatusCode);

        var admin = Client(w.SuperAdminToken);
        var r = await admin.PostAsJsonAsync("/api/pricing/simulate", Reference);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var text = await r.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;
        var cell = body.GetProperty("licensed").EnumerateArray().Single(s => s.GetProperty("key").GetString() == "licensed:100:24");
        Assert.Equal(15600m, cell.GetProperty("monthlyTotal").GetDecimal());
        Assert.Equal(JsonValueKind.Null, cell.GetProperty("blocks").ValueKind);
        Assert.DoesNotContain("4990", text);

        var internalView = await Body(await admin.PostAsJsonAsync("/api/pricing/simulate?includeInternal=true", Reference));
        Assert.Equal(0.63m, internalView.GetProperty("licensed")[0].GetProperty("blocks").GetProperty("platform").GetDecimal());
    }

    [Fact]
    public async Task Simulations_GetSequentialNumbers_AndRoundTrip()
    {
        var admin = Client(_factory.World.SuperAdminToken);
        var request = new { institutionName = "Faculdade Prospect", input = Reference, selectedScenarios = new[] { "per_student", "licensed:100:24" } };

        var first = await Body(await admin.PostAsJsonAsync("/api/pricing/simulations", request));
        var second = await Body(await admin.PostAsJsonAsync("/api/pricing/simulations", request));
        Assert.True(first.GetProperty("number").GetInt32() >= 1);
        Assert.Equal(first.GetProperty("number").GetInt32() + 1, second.GetProperty("number").GetInt32());

        var id = first.GetProperty("id").GetInt32();
        var read = await Body(await admin.GetAsync($"/api/pricing/simulations/{id}"));
        Assert.Equal("Faculdade Prospect", read.GetProperty("institutionName").GetString());
        Assert.Equal(2, read.GetProperty("selectedScenarios").GetArrayLength());
        Assert.Equal(48600m, read.GetProperty("results").GetProperty("perStudent").GetProperty("monthlyTotal").GetDecimal());

        var copy = await admin.PostAsync($"/api/pricing/simulations/{id}/duplicate", null);
        Assert.Equal(HttpStatusCode.Created, copy.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/pricing/simulations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/pricing/simulations/{id}")).StatusCode);
    }

    [Fact]
    public async Task Contract_OneActivePerInstitution_ModeLabel_AndTopUp()
    {
        var w = _factory.World;
        var admin = Client(w.SuperAdminToken);
        var url = $"/api/universities/{w.B.UniversityId}/contracts";
        var contract = new
        {
            pricingMode = "Licensed", chatOnlyStudents = 7400, bothStudents = 600, messageLimitPerStudent = 100,
            messageCapScope = "institution", correctionsPerStudentPerYear = 24, lengthMonths = 12,
            priceChatOnly = 1.83m, priceBoth = 3.43m, monthlyTotal = 15600m,
        };

        var created = await admin.PostAsJsonAsync(url, contract);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await Body(created);
        var contractId = body.GetProperty("id").GetInt32();
        try
        {
            Assert.Equal(14400, body.GetProperty("correctionsIncluded").GetInt32());
            Assert.Equal("institution", body.GetProperty("messageCapScope").GetString());
            Assert.Equal("v3", body.GetProperty("formulaSnapshot").GetProperty("pricingVersion").GetString());

            var second = await admin.PostAsJsonAsync(url, contract);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Equal("active_contract_exists", (await Body(second)).GetProperty("code").GetString());

            var tampered = await admin.PutAsJsonAsync($"{url}/{contractId}", new
            {
                pricingMode = "Licensed", chatOnlyStudents = 7400, bothStudents = 600, messageLimitPerStudent = 100,
                correctionsPerStudentPerYear = 24, lengthMonths = 12, monthlyTotal = 1000m,
            });
            Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
            Assert.Equal("tampered_value", (await Body(tampered)).GetProperty("code").GetString());

            var topUp = await admin.PostAsJsonAsync($"{url}/{contractId}/top-ups", new { quantity = 500 });
            Assert.Equal(HttpStatusCode.Created, topUp.StatusCode);
            Assert.Equal(400m, (await Body(topUp)).GetProperty("priceBRL").GetDecimal());

            // B's own staff see their mode; A's staff can't reach B's contracts.
            var detail = await Body(await Client(w.B.ManagerToken).GetAsync($"/api/universities/{w.B.UniversityId}"));
            Assert.Equal("Licensed", detail.GetProperty("pricingMode").GetString());
            Assert.Equal(HttpStatusCode.Forbidden, (await Client(w.A.ManagerToken).GetAsync(url)).StatusCode);
        }
        finally
        {
            var ended = await admin.PostAsJsonAsync($"{url}/{contractId}/end", new { reason = "test" });
            Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        }

        var after = await Body(await Client(w.B.ManagerToken).GetAsync($"/api/universities/{w.B.UniversityId}"));
        Assert.Equal("PerStudentUnlimited", after.GetProperty("pricingMode").GetString());
    }
}
