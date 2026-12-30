using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Controllers;

/// <summary>A rule of the statement of work said no (SowRules): 409 with its sentence.</summary>
public sealed class SowRefusalsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not SowRefusedException refused) return;
        context.Result = new ConflictObjectResult(new { error = refused.Message });
        context.ExceptionHandled = true;
    }
}
