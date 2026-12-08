using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>An institution's grading-mode settings plus the mode that actually applies.</summary>
public record GradingModeState(
    int UniversityId,
    string InstitutionType,
    string GradingMode,
    string EffectiveMode,
    DateTime? ChangedAt,
    int? ChangedByUserId,
    string? ContractRef,
    bool EducationInstitution = false,
    bool GuardedScore = false,
    ScoreAttestationView? Attestation = null);

/// <summary>
/// What a MEC institution attests before score mode (Resolução CNE/CP 1/2026 high-risk safeguards).
/// Every item must be true; the signatory is the person at the institution who answers for it.
/// </summary>
public record ScoreAttestation(
    string SignatoryName,
    string SignatoryRole,
    bool ImpactAssessment,
    bool DataProtectionReport,
    bool StudentsInformed,
    bool ContestChannel,
    bool HumanDecision)
{
    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(SignatoryName) && !string.IsNullOrWhiteSpace(SignatoryRole)
        && ImpactAssessment && DataProtectionReport && StudentsInformed && ContestChannel && HumanDecision;
}

public record ScoreAttestationView(ScoreAttestation Attestation, DateTime AttestedAt, int? AttestedByUserId);

/// <summary>
/// Reads and changes an institution's grading mode (see <see cref="Utilities.GradingModes"/>).
/// Changing it is super_admin only, audit-logged, and score mode needs a corporate
/// institution plus a contract reference.
/// </summary>
public interface IGradingModeService
{
    /// <summary>Super_admin view of the setting. Throws KeyNotFound / UnauthorizedAccess.</summary>
    Task<GradingModeState> GetAsync(int universityId, User currentUser);

    /// <summary>
    /// Super_admin only. Throws ArgumentException for unknown values or a forbidden
    /// combination (score on a non-corporate institution, or score without a contract ref).
    /// </summary>
    Task<GradingModeState> SetAsync(int universityId, string institutionType, string gradingMode,
        string? contractRef, User currentUser, ScoreAttestation? attestation = null);

    /// <summary>
    /// What the Moodle plugin should do for this institution. <paramref name="institutionKey"/>
    /// is true when the caller used the institution's own key (not the legacy shared key).
    /// Throws KeyNotFound when the university does not exist.
    /// </summary>
    Task<GradingModeState> GetForExternalAsync(int universityId, bool institutionKey);
}
