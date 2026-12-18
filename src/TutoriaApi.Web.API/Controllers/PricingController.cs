using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// The Calculadora (Tutoria staff only): pricing catalog, live simulation of both modes and saved
/// simulations. Internals (blocks, platform value, minimums, break-even) only with includeInternal=true.
/// </summary>
[ApiController]
[Route("api/pricing")]
[Authorize(Policy = "SuperAdminOnly")]
public class PricingController : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IPricingSimulationService _pricing;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<PricingController> _logger;

    public PricingController(IPricingSimulationService pricing, ICurrentUserService currentUser,
        ILogger<PricingController> logger)
    {
        _pricing = pricing;
        _currentUser = currentUser;
        _logger = logger;
    }

    [HttpGet("catalog")]
    public ActionResult<PricingCatalogView> Catalog()
    {
        try
        {
            return Ok(_pricing.GetCatalog());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading the pricing catalog");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("simulate")]
    public ActionResult<SimulationResult> Simulate([FromBody] SimulateRequest request, [FromQuery] bool includeInternal = false)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            return Ok(_pricing.Simulate(request.ToModel(), includeInternal));
        }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error simulating prices");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpGet("simulations")]
    public async Task<ActionResult<PaginatedResponse<PricingSimulationSummaryDto>>> List(
        [FromQuery] string? search = null, [FromQuery] int page = 1, [FromQuery] int size = 20)
    {
        try
        {
            page = Math.Max(1, page);
            size = Math.Clamp(size, 1, 100);
            var (items, total) = await _pricing.ListAsync(search, page, size);
            return Ok(new PaginatedResponse<PricingSimulationSummaryDto>
            {
                Items = items.Select(PricingSimulationSummaryDto.From).ToList(),
                Total = total, Page = page, Size = size, Pages = (int)Math.Ceiling(total / (double)size),
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error listing pricing simulations");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpGet("simulations/{simulationId:int}")]
    public async Task<ActionResult<PricingSimulationDto>> Get(int simulationId, [FromQuery] bool includeInternal = false)
    {
        try
        {
            var s = await _pricing.GetAsync(simulationId);
            if (s == null) return NotFound(new { message = "Simulation not found" });
            return Ok(ToDto(s, includeInternal));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading pricing simulation {Id}", simulationId);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("simulations")]
    public async Task<ActionResult<PricingSimulationDto>> Create([FromBody] SaveSimulationRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var s = await _pricing.CreateAsync(request.ToCommand(), _currentUser.GetCurrentUser());
            return CreatedAtAction(nameof(Get), new { simulationId = s.Id }, ToDto(s, false));
        }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving a pricing simulation");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPut("simulations/{simulationId:int}")]
    public async Task<ActionResult<PricingSimulationDto>> Update(int simulationId, [FromBody] SaveSimulationRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var s = await _pricing.UpdateAsync(simulationId, request.ToCommand(), _currentUser.GetCurrentUser());
            return Ok(ToDto(s, false));
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "Simulation not found" }); }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating pricing simulation {Id}", simulationId);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("simulations/{simulationId:int}/duplicate")]
    public async Task<ActionResult<PricingSimulationDto>> Duplicate(int simulationId)
    {
        try
        {
            var s = await _pricing.DuplicateAsync(simulationId, _currentUser.GetCurrentUser());
            return CreatedAtAction(nameof(Get), new { simulationId = s.Id }, ToDto(s, false));
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "Simulation not found" }); }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error duplicating pricing simulation {Id}", simulationId);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpDelete("simulations/{simulationId:int}")]
    public async Task<ActionResult> Delete(int simulationId)
    {
        try
        {
            return await _pricing.DeleteAsync(simulationId, _currentUser.GetCurrentUser())
                ? NoContent()
                : NotFound(new { message = "Simulation not found" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting pricing simulation {Id}", simulationId);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    private static PricingSimulationDto ToDto(Core.Entities.PricingSimulation s, bool includeInternal)
    {
        var results = JsonSerializer.Deserialize<SimulationResult>(s.ResultsJson, Json);
        var summary = PricingSimulationSummaryDto.From(s);
        return new PricingSimulationDto
        {
            Id = summary.Id,
            Number = summary.Number,
            InstitutionName = summary.InstitutionName,
            UniversityId = summary.UniversityId,
            PricingVersion = summary.PricingVersion,
            CreatedByName = summary.CreatedByName,
            CreatedAt = summary.CreatedAt,
            UpdatedAt = summary.UpdatedAt,
            Input = JsonDocument.Parse(s.InputsJson).RootElement.Clone(),
            Results = results == null ? null : includeInternal ? results : PricingCalculator.Redact(results),
            SelectedScenarios = JsonSerializer.Deserialize<List<string>>(s.SelectedScenariosJson, Json) ?? new(),
        };
    }

    private ObjectResult Refusal(ApiErrorException ex)
        => StatusCode(ex.Status, new { code = ex.Code, message = ex.Message, details = (ex as PricingRuleException)?.Details });
}
