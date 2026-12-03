using System;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;

namespace QueryTree.Api
{
    /// <summary>
    /// A missing or invalid anti-forgery token gets the standard error envelope (400, code
    /// <see cref="ApiConventions.Antiforgery"/>) instead of the framework's bare 400 /
    /// ProblemDetails, so clients can tell it apart from a validation error and fetch a new token.
    /// Runs before [ApiController]'s client-error mapping (order -2000).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true)]
    public sealed class ApiAntiforgeryFailureAttribute : Attribute, IAlwaysRunResultFilter, IOrderedFilter
    {
        public int Order => -3000;

        public void OnResultExecuting(ResultExecutingContext context)
        {
            if (context.Result is IAntiforgeryValidationFailedResult)
            {
                context.Result = new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.Antiforgery,
                    "The anti-forgery token is missing or invalid. Fetch a new one from GET /api/v1/antiforgery and try again."))
                {
                    StatusCode = StatusCodes.Status400BadRequest
                };
            }
        }

        public void OnResultExecuted(ResultExecutedContext context) { }
    }
}
