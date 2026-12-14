using Microsoft.AspNetCore.Http;
using TutoriaApi.Infrastructure.Middleware;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Response bodies with tokens, MFA secrets, backup codes or keys never reach the logs.</summary>
public class RequestLoggingRedactionTests
{
    [Theory]
    [InlineData("/api/auth/login", true)]
    [InlineData("/api/auth/refresh", true)]
    [InlineData("/api/auth/mfa/setup", true)]
    [InlineData("/api/auth/mfa/enable", true)]
    [InlineData("/api/auth/impersonate", true)]
    [InlineData("/api/users/5/mfa/reset", true)]
    [InlineData("/api/universities/3/api-keys", true)]
    [InlineData("/api/ModuleAccessTokens/2", true)]
    [InlineData("/api/student-app/login", true)]
    [InlineData("/api/courses/3", false)]
    [InlineData("/api/staff/home", false)]
    public void CarriesCredentials(string path, bool expected)
    {
        Assert.Equal(expected, RequestResponseLoggingMiddleware.CarriesCredentials(new PathString(path)));
    }
}
