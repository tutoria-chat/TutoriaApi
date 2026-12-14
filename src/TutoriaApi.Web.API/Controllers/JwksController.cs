using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Infrastructure.Helpers;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Public keys that verify this API's RS256 tokens (other services verify locally with them).
/// <c>{ "keys": [] }</c> until Jwt:RsaPrivateKeyPem and Jwt:RsaKeyId are configured.
/// </summary>
[ApiController]
[Route(".well-known")]
[AllowAnonymous]
public class JwksController : ControllerBase
{
    private readonly JwtSigningKeys _keys;

    public JwksController(JwtSigningKeys keys)
    {
        _keys = keys;
    }

    [HttpGet("jwks.json")]
    public IActionResult Get()
    {
        Response.Headers.CacheControl = "public, max-age=300";
        return Ok(_keys.Jwks());
    }
}
