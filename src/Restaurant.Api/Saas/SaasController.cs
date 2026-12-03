using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Api.Saas;

[ApiController]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true)]
[TypeFilter(typeof(SaasExceptionFilter))]
[RequestSizeLimit(32768)]
public abstract class SaasController : ControllerBase;

public sealed class SaasExceptionFilter(ProblemDetailsFactory problems) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is SaasProblem error)
        {
            context.Result = new ObjectResult(problems.CreateProblemDetails(
                context.HttpContext, error.Status, error.Title, detail: error.Detail))
            {
                StatusCode = error.Status,
                ContentTypes = { "application/problem+json" }
            };
            context.ExceptionHandled = true;
        }
    }
}
