using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Base for the versioned JSON API controllers (/api/v1).
    ///
    /// - Resolves the signed-in user once per request, before the action runs, as
    ///   <see cref="Me"/>. A cookie for an account that no longer exists gets the standard
    ///   401, so actions never check for a missing user. ([AllowAnonymous] actions skip this.)
    /// - Loads connections and queries together with the access check
    ///   (<see cref="LoadConnection"/>, <see cref="LoadQuery"/>); the caller's database
    ///   roles are read once per request.
    /// - Builds the standard error envelope results.
    /// </summary>
    [ApiController]
    [Authorize]
    [AutoValidateAntiforgeryToken]
    [ApiAntiforgeryFailure]
    [TypeFilter(typeof(ApiValidationExceptionFilter))]
    public abstract class ApiV1Controller : ControllerBase, IAsyncActionFilter
    {
        protected ApplicationDbContext Db { get; }
        protected UserManager<ApplicationUser> Users { get; }

        private ApplicationUser? _me;
        private Dictionary<int, UserDatabaseTypes>? _myRoles;

        protected ApiV1Controller(ApplicationDbContext dbContext, UserManager<ApplicationUser> userManager)
        {
            Db = dbContext;
            Users = userManager;
        }

        // ------------------------------------------------------------- current user

        /// <inheritdoc />
        [NonAction]
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            bool anonymous = context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any();
            if (!anonymous)
            {
                string? userId = Users.GetUserId(User);
                _me = userId == null
                    ? null
                    : await Db.ApplicationUsers.Include(u => u.Organisation).FirstOrDefaultAsync(u => u.Id == userId);
                if (_me == null)
                {
                    context.Result = NotAuthenticated();
                    return;
                }
            }
            await next();
        }

        /// <summary>The signed-in user (always set on actions that aren't [AllowAnonymous]).</summary>
        protected ApplicationUser Me =>
            _me ?? throw new InvalidOperationException("Me is only available on actions that require sign-in.");

        // -------------------------------------------------------------- permissions

        /// <summary>
        /// The caller's role on a database: members of the owning organisation count as
        /// Admin (a long-standing rule); otherwise their most privileged access row, if any.
        /// </summary>
        protected UserDatabaseTypes? RoleOn(DatabaseConnection c)
        {
            if (c.OrganisationId == Me.OrganisationId) return UserDatabaseTypes.Admin;

            _myRoles ??= Db.UserDatabaseConnections
                .Where(uc => uc.ApplicationUserID == Me.Id)
                .Select(uc => new { uc.DatabaseConnectionID, uc.Type })
                .AsEnumerable()
                .GroupBy(uc => uc.DatabaseConnectionID)
                // Admin = 1 < ReportBuilder = 2 < ReportViewer = 3
                .ToDictionary(g => g.Key, g => g.Min(uc => uc.Type));

            return _myRoles.TryGetValue(c.DatabaseConnectionID, out var role) ? role : null;
        }

        protected bool Can(DatabaseConnection c, DatabaseAccess need)
            => RoleOn(c) is UserDatabaseTypes role && PermissionMgr.Allows(role, need);

        protected ConnectionPermissionsDto PermissionsFor(DatabaseConnection c) => new(
            Can(c, DatabaseAccess.BuildReports),
            Can(c, DatabaseAccess.Admin),
            Can(c, DatabaseAccess.Admin),
            Can(c, DatabaseAccess.Admin));

        /// <summary>
        /// A connection (with its organisation and SSH key) the caller may use for
        /// <paramref name="need"/>, or null when it doesn't exist or they may not; answer
        /// null with <see cref="ResourceNotFound"/>.
        /// </summary>
        protected DatabaseConnection? LoadConnection(int id, DatabaseAccess need,
            Func<IQueryable<DatabaseConnection>, IQueryable<DatabaseConnection>>? include = null)
        {
            IQueryable<DatabaseConnection> query = Db.DatabaseConnections
                .Include(d => d.Organisation)
                .Include(d => d.SshKeyFile);
            if (include != null) query = include(query);

            var connection = query.FirstOrDefault(d => d.DatabaseConnectionID == id);
            return connection != null && Can(connection, need) ? connection : null;
        }

        /// <summary>
        /// A saved query (with its authors, schedule and connection) the caller may use for
        /// <paramref name="need"/> on its database, or null.
        /// </summary>
        protected Query? LoadQuery(int id, DatabaseAccess need)
        {
            var query = Db.Queries
                .Include(q => q.CreatedBy)
                .Include(q => q.LastEditedBy)
                .Include(q => q.ScheduledReport)
                .Include(q => q.DatabaseConnection)
                    .ThenInclude(c => c.Organisation)
                .FirstOrDefault(q => q.QueryID == id);
            return query?.DatabaseConnection != null && Can(query.DatabaseConnection, need) ? query : null;
        }

        /// <summary>
        /// Absolute URL of a page in the React SPA (used in emails), e.g. SpaUrl("/reports/5").
        /// </summary>
        protected string SpaUrl(string pathAndQuery) => SpaLinks.Absolute(Request, pathAndQuery);

        // ------------------------------------------------------------- result helpers

        private static ObjectResult Error(int status, string code, string message, Dictionary<string, string[]>? details = null)
            => new(ApiConventions.Envelope(code, message, details)) { StatusCode = status };

        /// <summary>401: not signed in, or the session's account no longer exists.</summary>
        protected static ObjectResult NotAuthenticated()
            => Error(StatusCodes.Status401Unauthorized, ApiConventions.Unauthorized, "Authentication is required.");

        /// <summary>
        /// 404 used both when a resource doesn't exist and when the caller lacks access,
        /// matching the existing app's behaviour (don't leak which case it was).
        /// </summary>
        protected static ObjectResult ResourceNotFound()
            => Error(StatusCodes.Status404NotFound, ApiConventions.NotFound, "The requested resource was not found.");

        /// <summary>400 validation error, optionally naming the request field it concerns.</summary>
        protected static ObjectResult Validation(string message, string? field = null, string? detail = null)
            => Error(StatusCodes.Status400BadRequest, ApiConventions.Validation, message,
                field == null ? null : new Dictionary<string, string[]> { [field] = new[] { detail ?? message } });

        /// <summary>400 validation error with messages for several fields.</summary>
        protected static ObjectResult ValidationDetails(string message, Dictionary<string, string[]> details)
            => Error(StatusCodes.Status400BadRequest, ApiConventions.Validation, message, details);

        /// <summary>502: the user's database rejected or couldn't run the query.</summary>
        protected static ObjectResult Upstream(string? message)
            => Error(StatusCodes.Status502BadGateway, ApiConventions.UpstreamError, message ?? "The query could not be executed.");

        /// <summary>500 with a message the user can act on (details belong in the log).</summary>
        protected static ObjectResult ServerError(string message)
            => Error(StatusCodes.Status500InternalServerError, ApiConventions.Internal, message);

        /// <summary>422: a saved report definition that can't be run.</summary>
        protected static ObjectResult InvalidDefinition(string message)
            => Error(StatusCodes.Status422UnprocessableEntity, ApiConventions.InvalidDefinition, message);

        /// <summary>
        /// The error for a saved report that failed to run (<see cref="DbManager.GetSavedQueryData"/>),
        /// or null when it ran: 422 <c>invalid_definition</c> when the saved definition can't be
        /// run at all, 502 <c>upstream_error</c> when the database rejected the query.
        /// </summary>
        protected static ObjectResult? ReportFailure(QueryResponse data)
        {
            if (data.DefinitionRejected) return InvalidDefinition(data.ErrorText);
            if (data.Status != "ok") return Upstream(data.ErrorText);
            return null;
        }
    }
}
