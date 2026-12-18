using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Contracts of an institution (Tutoria staff only). The server recomputes every value; prices below
/// the minimum and setup changes need confirmation and are audit-logged. Contracts end only by hand.
/// </summary>
[ApiController]
[Route("api/universities/{id:int}/contracts")]
[Authorize(Policy = "SuperAdminOnly")]
public class UniversityContractsController : ControllerBase
{
    private readonly IUniversityContractService _contracts;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<UniversityContractsController> _logger;

    public UniversityContractsController(IUniversityContractService contracts, ICurrentUserService currentUser,
        ILogger<UniversityContractsController> logger)
    {
        _contracts = contracts;
        _currentUser = currentUser;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<List<UniversityContractDto>>> List(int id)
    {
        try
        {
            var list = await _contracts.ListAsync(id);
            return Ok(list.Select(UniversityContractDto.From).ToList());
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error listing contracts of university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost]
    public async Task<ActionResult<UniversityContractDto>> Create(int id, [FromBody] ContractRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var contract = await _contracts.CreateAsync(id, request.ToCommand(), _currentUser.GetCurrentUser());
            return StatusCode(201, UniversityContractDto.From(contract));
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating a contract for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPut("{contractId:int}")]
    public async Task<ActionResult<UniversityContractDto>> Update(int id, int contractId, [FromBody] ContractRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var contract = await _contracts.UpdateAsync(id, contractId, request.ToCommand(), _currentUser.GetCurrentUser());
            return Ok(UniversityContractDto.From(contract));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating contract {ContractId} of university {Id}", contractId, id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("{contractId:int}/end")]
    public async Task<ActionResult<UniversityContractDto>> End(int id, int contractId, [FromBody] EndContractRequest? request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var contract = await _contracts.EndAsync(id, contractId, request?.Reason, _currentUser.GetCurrentUser());
            return Ok(UniversityContractDto.From(contract));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error ending contract {ContractId} of university {Id}", contractId, id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("{contractId:int}/top-ups")]
    public async Task<ActionResult<ContractTopUpDto>> TopUp(int id, int contractId, [FromBody] CorrectionsTopUpRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var topUp = await _contracts.AddCorrectionsTopUpAsync(id, contractId, request.Quantity, request.Note,
                _currentUser.GetCurrentUser());
            return StatusCode(201, ContractTopUpDto.From(topUp));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (ApiErrorException ex) { return Refusal(ex); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adding corrections to contract {ContractId} of university {Id}", contractId, id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    private ObjectResult Refusal(ApiErrorException ex)
        => StatusCode(ex.Status, new { code = ex.Code, message = ex.Message, details = (ex as PricingRuleException)?.Details });
}
