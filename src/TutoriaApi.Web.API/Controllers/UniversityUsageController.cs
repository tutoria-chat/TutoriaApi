using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// The institution's contract usage (pricing v3): mode, prices, limits, corrections balance and projection, this
/// month's chat use and the banner alerts. Super admins, and staff of THAT institution with subscription:manage
/// (staff of another institution get 403 from the tenant scope). Never the formula, percentages or AI costs.
/// </summary>
[ApiController]
[Route("api/universities/{id:int}/usage")]
[Authorize(Policy = "BillingAccess")]
public class UniversityUsageController : ControllerBase
{
    private readonly IUsageService _usage;
    private readonly ILogger<UniversityUsageController> _logger;

    public UniversityUsageController(IUsageService usage, ILogger<UniversityUsageController> logger)
    {
        _usage = usage;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<UniversityUsageDto>> Get(int id)
    {
        try
        {
            return Ok(UniversityUsageDto.From(await _usage.GetUsageAsync(id)));
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (TenantViolationException) { return StatusCode(403, new { code = "forbidden", message = "Você não tem acesso a esta instituição." }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading usage of university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }
}
