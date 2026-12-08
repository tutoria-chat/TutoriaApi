using System.Text.Json;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;

namespace TutoriaApi.Infrastructure.Services;

public class GradingModeService : IGradingModeService
{
    private readonly IUniversityRepository _universityRepository;
    private readonly IAuditLogService _auditLogService;
    private readonly ILogger<GradingModeService> _logger;

    public GradingModeService(
        IUniversityRepository universityRepository,
        IAuditLogService auditLogService,
        ILogger<GradingModeService> logger)
    {
        _universityRepository = universityRepository;
        _auditLogService = auditLogService;
        _logger = logger;
    }

    public async Task<GradingModeState> GetAsync(int universityId, User currentUser)
    {
        RequireSuperAdmin(currentUser);
        var university = await _universityRepository.GetByIdAsync(universityId)
            ?? throw new KeyNotFoundException($"University {universityId} not found");
        return ToState(university, trustedCaller: true);
    }

    public async Task<GradingModeState> SetAsync(int universityId, string institutionType, string gradingMode,
        string? contractRef, User currentUser, ScoreAttestation? attestation = null)
    {
        RequireSuperAdmin(currentUser);

        institutionType = (institutionType ?? "").Trim().ToLowerInvariant();
        gradingMode = (gradingMode ?? "").Trim().ToLowerInvariant();
        contractRef = string.IsNullOrWhiteSpace(contractRef) ? null : contractRef.Trim();

        if (!GradingModes.IsValidInstitutionType(institutionType))
            throw new ArgumentException("Unknown institution type");
        if (!GradingModes.IsValidMode(gradingMode))
            throw new ArgumentException("Unknown grading mode");
        // MEC institution + score = guarded score: the institution attests the CNE/CP 1/2026
        // high-risk safeguards every time it is switched on.
        var needsAttestation = gradingMode == GradingModes.Score && institutionType != GradingModes.InstitutionCorporate;
        if (needsAttestation && attestation is not { IsComplete: true })
            throw new ArgumentException(
                "Score mode at a MEC institution needs the institution's safeguards attestation: signatory name and role, and every item confirmed");
        if (attestation != null && (attestation.SignatoryName.Length > 200 || attestation.SignatoryRole.Length > 200))
            throw new ArgumentException("Signatory name and role cannot exceed 200 characters");
        if (!GradingModes.IsAllowedCombination(institutionType, gradingMode, needsAttestation))
            throw new ArgumentException("Unsupported grading mode for this institution");
        if (gradingMode == GradingModes.Score && contractRef == null)
            throw new ArgumentException("Score mode needs a contract reference");
        if (contractRef is { Length: > 255 })
            throw new ArgumentException("Contract reference cannot exceed 255 characters");

        var university = await _universityRepository.GetByIdAsync(universityId)
            ?? throw new KeyNotFoundException($"University {universityId} not found");

        var oldType = university.InstitutionType;
        var oldMode = university.GradingMode;
        var oldContract = university.GradingModeContractRef;
        var now = DateTime.UtcNow;

        string? attestationJson = null;
        if (needsAttestation)
        {
            attestationJson = JsonSerializer.Serialize(attestation with
            {
                SignatoryName = attestation!.SignatoryName.Trim(),
                SignatoryRole = attestation.SignatoryRole.Trim(),
            });
            // Stored first: the database refuses score at a MEC institution without it.
            await _universityRepository.SetScoreAttestationAsync(universityId, attestationJson, currentUser.UserId, now);
            university.ScoreAttestationJson = attestationJson;
            university.ScoreAttestedAt = now;
            university.ScoreAttestedByUserId = currentUser.UserId;
        }

        await _universityRepository.SetGradingModeAsync(
            universityId, institutionType, gradingMode, contractRef, currentUser.UserId, now);

        await _auditLogService.LogAsync(
            userId: currentUser.UserId,
            username: currentUser.Username,
            universityId: universityId,
            action: "UpdateGradingMode",
            entityType: "University",
            entityId: universityId,
            entityName: university.Name,
            changes: new Dictionary<string, (object? OldValue, object? NewValue)>
            {
                ["InstitutionType"] = (oldType, institutionType),
                ["GradingMode"] = (oldMode, gradingMode),
                ["GradingModeContractRef"] = (oldContract, contractRef),
                ["ScoreAttestation"] = (null, attestationJson),
            });

        _logger.LogWarning(
            "Grading mode for university {UniversityId} changed by user {UserId}: {OldType}/{OldMode} -> {NewType}/{NewMode} (contract {Contract})",
            universityId, currentUser.UserId, oldType, oldMode, institutionType, gradingMode, contractRef);

        university.InstitutionType = institutionType;
        university.GradingMode = gradingMode;
        university.GradingModeContractRef = contractRef;
        university.GradingModeChangedAt = now;
        university.GradingModeChangedByUserId = currentUser.UserId;
        return ToState(university, trustedCaller: true);
    }

    public async Task<GradingModeState> GetForExternalAsync(int universityId, bool institutionKey)
    {
        var university = await _universityRepository.GetByIdAsync(universityId)
            ?? throw new KeyNotFoundException($"University {universityId} not found");
        return ToState(university, trustedCaller: institutionKey);
    }

    private static void RequireSuperAdmin(User currentUser)
    {
        if (currentUser.UserType != UserTypes.SuperAdmin)
            throw new UnauthorizedAccessException("Only super admins can change the grading mode");
    }

    private static GradingModeState ToState(University u, bool trustedCaller) => new(
        u.Id,
        u.InstitutionType,
        u.GradingMode,
        GradingModes.Effective(u, trustedCaller),
        u.GradingModeChangedAt,
        u.GradingModeChangedByUserId,
        u.GradingModeContractRef,
        GradingModes.IsEducation(u),
        GradingModes.IsGuardedScore(u, trustedCaller),
        ReadAttestation(u));

    private static ScoreAttestationView? ReadAttestation(University u)
    {
        if (u.ScoreAttestedAt == null || string.IsNullOrWhiteSpace(u.ScoreAttestationJson)) return null;
        try
        {
            var a = JsonSerializer.Deserialize<ScoreAttestation>(u.ScoreAttestationJson!);
            return a == null ? null : new ScoreAttestationView(a, u.ScoreAttestedAt.Value, u.ScoreAttestedByUserId);
        }
        catch (JsonException) { return null; }
    }
}
