using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Core.Entities;

/// <summary>
/// Who the Licensed message limit applies to. "student" (default): each student up to the limit per month.
/// "institution": a monthly pool of limit × students with the Central de apoio, shared by everyone (a
/// student may send more when others send less); admins see how close the pool is to running out, and
/// the per-student daily limit does NOT apply. Same price either way: it is the institution's preference.
/// </summary>
public static class MessageCapScopes
{
    public const string Student = "student";
    public const string Institution = "institution";

    public static bool IsValid(string? scope) => scope is Student or Institution;
}

public static class ContractStatuses
{
    public const string Active = "active";
    public const string Ended = "ended";
}

/// <summary>
/// What an institution contracted and at which price (super admin only). At most one active contract
/// per institution (partial unique index). Universities without one behave as today ("Por aluno, sem
/// limite" with no contract). Contracts never end, renew or charge by themselves: finance ends them by hand.
/// </summary>
public class UniversityContract : BaseEntity, ITenantScoped
{
    public int UniversityId { get; set; }
    /// <summary><see cref="Pricing.PricingModes"/>.</summary>
    public string PricingMode { get; set; } = Pricing.PricingModes.PerStudentUnlimited;
    public string Status { get; set; } = ContractStatuses.Active;

    public int ChatOnlyStudents { get; set; }
    public int BothStudents { get; set; }
    public int GradingOnlyStudents { get; set; }

    /// <summary>Licensed, with Central de apoio students: 50 | 100 | 200 messages per student per month.</summary>
    public int? MessageLimitPerStudent { get; set; }
    /// <summary><see cref="MessageCapScopes"/>: per student (default) or one pool for the institution.</summary>
    public string MessageCapScope { get; set; } = MessageCapScopes.Student;
    /// <summary>Licensed, with correction students: 16 | 24 | 32 | 48 | 60 corrections per student per year.</summary>
    public int? CorrectionsPerStudentPerYear { get; set; }
    /// <summary>6 or 12.</summary>
    public int LengthMonths { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }

    public decimal PriceChatOnly { get; set; }
    public decimal PriceBoth { get; set; }
    public decimal PriceGradingOnly { get; set; }
    public decimal MonthlyTotal { get; set; }
    public decimal ContractTotal { get; set; }
    public decimal SetupFee { get; set; }
    public bool ChargeSetup { get; set; } = true;
    /// <summary>Licensed only: corrections of the whole contract (top-ups are separate rows).</summary>
    public int? CorrectionsIncluded { get; set; }

    /// <summary>jsonb: pricing version "v3", constants, inputs, every block and the computed values, so a
    /// later catalog change never alters a signed contract.</summary>
    public string FormulaSnapshot { get; set; } = "{}";
    /// <summary>jsonb array of the derived fields a super admin set by hand (they stop following the formula).</summary>
    public string ManualFields { get; set; } = "[]";
    /// <summary>A super admin confirmed a price below the minimum of its type (audit-logged).</summary>
    public bool BelowMinimumConfirmed { get; set; }
    /// <summary>A super admin confirmed a setup other than the catalog's (waived or changed; audit-logged).</summary>
    public bool SetupOverrideConfirmed { get; set; }
    public string? BillingNote { get; set; }

    public int CreatedByUserId { get; set; }
    public int? UpdatedByUserId { get; set; }
    public DateTime? EndedAt { get; set; }
    public int? EndedByUserId { get; set; }
    public string? EndReason { get; set; }

    public ICollection<ContractTopUp> TopUps { get; set; } = new List<ContractTopUp>();
}

public static class ContractTopUpKinds
{
    public const string Corrections = "corrections";
}

/// <summary>Extra corrections granted by a super admin, at R$ 0,80 each. Never added automatically.</summary>
public class ContractTopUp : BaseEntity, ITenantScoped
{
    public int UniversityId { get; set; }
    public int ContractId { get; set; }
    public string Kind { get; set; } = ContractTopUpKinds.Corrections;
    public int Quantity { get; set; }
    public decimal PriceBRL { get; set; }
    public string? Note { get; set; }
    public int GrantedByUserId { get; set; }

    public UniversityContract? Contract { get; set; }
}

/// <summary>
/// Pricing simulation saved from the Calculadora (super admin only, not tied to a tenant: the institution
/// may be a prospect typed by hand). Results are always recomputed on the server when saved.
/// </summary>
public class PricingSimulation : BaseEntity
{
    /// <summary>Sequential number shown on the PDF (database sequence).</summary>
    public int Number { get; set; }
    public string InstitutionName { get; set; } = string.Empty;
    public int? UniversityId { get; set; }
    public string InputsJson { get; set; } = "{}";
    public string ResultsJson { get; set; } = "{}";
    public string PricingVersion { get; set; } = Pricing.PricingCatalog.Version;
    /// <summary>jsonb array of scenario keys chosen for the PDF/compare (up to 4).</summary>
    public string SelectedScenariosJson { get; set; } = "[]";
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
}
