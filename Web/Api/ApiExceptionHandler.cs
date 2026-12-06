using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace QueryTree.Api
{
    /// <summary>
    /// Formats unhandled exceptions as the standard API error JSON for /api requests.
    /// Other requests fall through to a plain-text 500 (see Program.cs).
    /// </summary>
    public sealed class ApiExceptionHandler : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
        {
            var logger = context.RequestServices.GetRequiredService<ILogger<ApiExceptionHandler>>();
            logger.LogError(exception, "Unhandled exception while handling {Path}", context.Request.Path);

            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(ApiConventions.ErrorJson(ApiConventions.Internal, "An unexpected error occurred."), cancellationToken);
                return true;
            }

            return false;
        }
    }
}
