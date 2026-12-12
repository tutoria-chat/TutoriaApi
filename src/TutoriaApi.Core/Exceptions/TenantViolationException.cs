namespace TutoriaApi.Core.Exceptions;

/// <summary>
/// Code tried to read or write across institutions without being allowed to.
/// This is a programming error or an attack, never a user mistake: surface it as 403/500, do not retry.
/// </summary>
public class TenantViolationException : InvalidOperationException
{
    public TenantViolationException(string message) : base(message)
    {
    }
}
