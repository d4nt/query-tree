using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace QueryTree.Api
{
    /// <summary>
    /// Makes model-binding and malformed-request failures on [ApiController] actions
    /// return the standard API error JSON (code "validation" / 400) instead of the
    /// default MVC error payload.
    /// </summary>
    public sealed class ApiValidationExceptionFilter : IExceptionFilter
    {
        public void OnException(ExceptionContext context)
        {
            if (context.Exception is BadHttpRequestException badRequest)
            {
                context.Result = new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.Validation,
                    "The request body could not be read as valid JSON."))
                {
                    StatusCode = StatusCodes.Status400BadRequest
                };
                context.ExceptionHandled = true;
                return;
            }

            var invalidModelState = context.ModelState
                .Where(kvp => kvp.Value.Errors.Count > 0)
                .ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value.Errors.Select(e => e.ErrorMessage).ToArray());

            if (invalidModelState.Count > 0)
            {
                context.Result = new ObjectResult(ApiConventions.Envelope(
                    ApiConventions.Validation,
                    "One or more validation errors occurred.",
                    invalidModelState))
                {
                    StatusCode = StatusCodes.Status400BadRequest
                };
                context.ExceptionHandled = true;
            }
        }
    }
}
