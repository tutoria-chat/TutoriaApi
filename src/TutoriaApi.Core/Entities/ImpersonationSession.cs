namespace TutoriaApi.Core.Entities;

/// <summary>
/// One "Entrar como": who acted as whom, why, and until when. The access token carries the session id;
/// a token whose session ended (stop) or expired is refused on every request.
/// </summary>
public class ImpersonationSession : BaseEntity
{
    public int ImpersonatorUserId { get; set; }
    public int TargetUserId { get; set; }
    public required string Reason { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? EndedAt { get; set; }
}
