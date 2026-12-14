using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TutoriaApi.Core.Constants;

namespace TutoriaApi.Web.API.Auth;

/// <summary>
/// Refuses the action (403 <c>not_during_impersonation</c>) when the token was issued by "Entrar como"
/// (carries <c>impersonator_id</c>): credentials, MFA, API keys, deleting people and starting another
/// impersonation stay with the real person.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class NotDuringImpersonationAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.HttpContext.User.HasClaim(c => c.Type == ImpersonationClaims.ImpersonatorId))
        {
            context.Result = new ObjectResult(new
            {
                code = "not_during_impersonation",
                message = "Esta ação não é permitida enquanto você está entrando como outra pessoa.",
            })
            { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}
