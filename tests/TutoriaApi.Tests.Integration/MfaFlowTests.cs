using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Tests.Integration;

/// <summary>Staff TOTP MFA through the real login, refresh and verify endpoints.</summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class MfaFlowTests
{
    private readonly ApiFactory _factory;

    public MfaFlowTests(ApiFactory factory) => _factory = factory;

    private async Task<Core.Entities.User> NewStaffAsync(string type = "professor")
    {
        using var scope = _factory.Services.CreateScope();
        return await TwoInstitutions.AddStaffAsync(scope.ServiceProvider.GetRequiredService<TutoriaDbContext>(), _factory.World.A, type);
    }

    private HttpClient Client(string? token = null)
    {
        var client = _factory.CreateClient();
        if (token != null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<JsonElement> LoginAsync(string username)
    {
        var response = await Client().PostAsJsonAsync("/api/auth/login", new
        {
            username, password = TwoInstitutions.StaffPassword,
            clientId = TwoInstitutions.ClientId, clientSecret = TwoInstitutions.ClientSecret,
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private static string Code(string secret, int stepOffset)
        => Totp.Compute(Base32.Decode(secret), Totp.TimeStep(DateTimeOffset.UtcNow) + stepOffset);

    [Fact]
    public async Task EnableThenLoginNeedsTheSecondStep()
    {
        var user = await NewStaffAsync();
        var first = await LoginAsync(user.Username);
        var access = first.GetProperty("accessToken").GetString()!;
        var preMfaRefresh = first.GetProperty("refreshToken").GetString()!;
        var me = Client(access);

        var status = await Json(await me.GetAsync("/api/auth/mfa/status"));
        Assert.True(status.GetProperty("available").GetBoolean());
        Assert.False(status.GetProperty("enabled").GetBoolean());

        var setup = await Json(await me.PostAsync("/api/auth/mfa/setup", null));
        var secret = setup.GetProperty("secret").GetString()!;
        Assert.StartsWith("otpauth://totp/Tutoria:", setup.GetProperty("otpauthUri").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await me.PostAsJsonAsync("/api/auth/mfa/enable", new { code = "000000" })).StatusCode);
        var enabled = await me.PostAsJsonAsync("/api/auth/mfa/enable", new { code = Code(secret, 0) });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        var backupCodes = (await Json(enabled)).GetProperty("backupCodes").EnumerateArray().Select(c => c.GetString()!).ToList();
        Assert.Equal(10, backupCodes.Count);

        // Password step: no tokens, only the second-step token.
        var challenge = await LoginAsync(user.Username);
        Assert.True(challenge.GetProperty("mfaRequired").GetBoolean());
        Assert.False(challenge.TryGetProperty("accessToken", out _));
        Assert.False(challenge.TryGetProperty("refreshToken", out _));
        var mfaToken = challenge.GetProperty("mfaToken").GetString()!;

        var wrong = await Client().PostAsJsonAsync("/api/auth/mfa/verify", new { mfaToken, code = "000000" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal("invalid_code", (await Json(wrong)).GetProperty("code").GetString());

        var verified = await Client().PostAsJsonAsync("/api/auth/mfa/verify", new { mfaToken, code = Code(secret, 1) });
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        var login = await Json(verified);
        Assert.Equal(user.UserId, login.GetProperty("userId").GetInt32());
        Assert.Equal("professor", login.GetProperty("userType").GetString());
        Assert.False(string.IsNullOrEmpty(login.GetProperty("refreshToken").GetString()));
        var verifiedAccess = login.GetProperty("accessToken").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Client(verifiedAccess).GetAsync("/api/auth/me")).StatusCode);

        // Single use.
        var again = await Client().PostAsJsonAsync("/api/auth/mfa/verify", new { mfaToken, code = backupCodes[0] });
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);

        // An already verified session keeps refreshing.
        var refreshed = await Client().PostAsJsonAsync("/api/auth/refresh", new { refreshToken = preMfaRefresh });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var refreshedAgain = await Client().PostAsJsonAsync("/api/auth/refresh",
            new { refreshToken = login.GetProperty("refreshToken").GetString() });
        Assert.Equal(HttpStatusCode.OK, refreshedAgain.StatusCode);

        // A backup code works once for the second step.
        var viaBackup = await Client().PostAsJsonAsync("/api/auth/mfa/verify",
            new { mfaToken = (await LoginAsync(user.Username)).GetProperty("mfaToken").GetString(), code = backupCodes[1] });
        Assert.Equal(HttpStatusCode.OK, viaBackup.StatusCode);

        // Disable with another backup code: the password alone signs in again.
        Assert.Equal(HttpStatusCode.NoContent,
            (await Client(verifiedAccess).PostAsJsonAsync("/api/auth/mfa/disable", new { code = backupCodes[2] })).StatusCode);
        Assert.True((await LoginAsync(user.Username)).TryGetProperty("accessToken", out _));
    }

    [Fact]
    public async Task FiveWrongCodes_KillTheChallenge()
    {
        var user = await NewStaffAsync("tutor");
        var access = (await LoginAsync(user.Username)).GetProperty("accessToken").GetString()!;
        var me = Client(access);
        var secret = (await Json(await me.PostAsync("/api/auth/mfa/setup", null))).GetProperty("secret").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await me.PostAsJsonAsync("/api/auth/mfa/enable", new { code = Code(secret, 0) })).StatusCode);

        var mfaToken = (await LoginAsync(user.Username)).GetProperty("mfaToken").GetString();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest,
                (await Client().PostAsJsonAsync("/api/auth/mfa/verify", new { mfaToken, code = "000000" })).StatusCode);
        var right = await Client().PostAsJsonAsync("/api/auth/mfa/verify", new { mfaToken, code = Code(secret, 1) });
        Assert.Equal(HttpStatusCode.Unauthorized, right.StatusCode);
        Assert.Equal("mfa_token_invalid", (await Json(right)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task SuperAdminResets_OthersCannot()
    {
        var user = await NewStaffAsync();
        var me = Client((await LoginAsync(user.Username)).GetProperty("accessToken").GetString()!);
        var secret = (await Json(await me.PostAsync("/api/auth/mfa/setup", null))).GetProperty("secret").GetString()!;
        await me.PostAsJsonAsync("/api/auth/mfa/enable", new { code = Code(secret, 0) });
        Assert.True((await LoginAsync(user.Username)).GetProperty("mfaRequired").GetBoolean());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await Client(_factory.World.A.ManagerToken).PostAsync($"/api/users/{user.UserId}/mfa/reset", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await Client(_factory.World.SuperAdminToken).PostAsync($"/api/users/{user.UserId}/mfa/reset", null)).StatusCode);
        Assert.True((await LoginAsync(user.Username)).TryGetProperty("accessToken", out _));
    }
}
