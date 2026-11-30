using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Base for the versioned JSON API controllers (/api/v1).
    /// Bundles the shared dependencies and the permission helpers used across the surface,
    /// and provides consistent JSON error results so controllers don't repeat themselves.
    /// </summary>
    [ApiController]
    [Authorize]
    [AutoValidateAntiforgeryToken]
    [TypeFilter(typeof(ApiValidationExceptionFilter))]
    public abstract class ApiV1Controller : ControllerBase
    {
        protected ApplicationDbContext Db { get; }
        protected UserManager<ApplicationUser> Users { get; }
        protected IPasswordManager Passwords { get; }
        protected DbManager DbMgr { get; }

        private ApplicationUser? _currentUser;

        protected ApiV1Controller(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager,
            DbManager dbManager)
        {
            Db = dbContext;
            Users = userManager;
            Passwords = passwordManager;
            DbMgr = dbManager;
        }

        /// <summary>
        /// The signed-in user, resolved lazily. May be null if the auth cookie references
        /// a deleted account; callers should treat a null user as unauthorized.
        /// </summary>
        protected ApplicationUser? CurrentUser
        {
            get
            {
                if (_currentUser == null)
                {
                    string? userId = Users.GetUserId(User);
                    if (userId != null)
                    {
                        _currentUser = Db.ApplicationUsers
                            .Include(u => u.Organisation)
                            .FirstOrDefault(u => u.Id == userId);
                    }
                }
                return _currentUser;
            }
        }

        protected List<UserDatabaseConnection> UserPermissions
        {
            get
            {
                var user = CurrentUser;
                if (user == null) return new List<UserDatabaseConnection>();
                return Db.UserDatabaseConnections
                    .Where(uc => uc.ApplicationUserID == user.Id)
                    .ToList();
            }
        }

        protected bool UserCanViewDatabase(DatabaseConnection c)
        {
            var u = CurrentUser;
            return u != null && (PermissionMgr.UserCanViewDatabase(UserPermissions, c) || c.OrganisationId == u.OrganisationId);
        }

        protected bool UserCanModifyQuery(DatabaseConnection c)
        {
            var u = CurrentUser;
            return u != null && (PermissionMgr.UserCanModifyQuery(UserPermissions, c) || c.OrganisationId == u.OrganisationId);
        }

        protected bool UserCanModifyDatabase(DatabaseConnection c)
        {
            var u = CurrentUser;
            return u != null && (PermissionMgr.UserCanModifyDatabase(UserPermissions, c) || c.OrganisationId == u.OrganisationId);
        }

        protected bool UserCanManageAccess(DatabaseConnection c)
        {
            var u = CurrentUser;
            return u != null && (PermissionMgr.UserCanManageDatabaseAccess(UserPermissions, c) || c.OrganisationId == u.OrganisationId);
        }

        protected bool UserCanDeleteDatabase(DatabaseConnection c)
        {
            var u = CurrentUser;
            return u != null && (PermissionMgr.UserCanDeleteDatabase(UserPermissions, c) || c.OrganisationId == u.OrganisationId);
        }

        protected ConnectionPermissionsDto PermissionsFor(DatabaseConnection c) => new(
            UserCanModifyQuery(c),
            UserCanModifyDatabase(c),
            UserCanManageAccess(c),
            UserCanDeleteDatabase(c));

        /// <summary>
        /// Absolute URL of a page in the React SPA (used in emails), e.g. SpaUrl("/reports/5").
        /// </summary>
        protected string SpaUrl(string pathAndQuery) => SpaLinks.Absolute(Request, pathAndQuery);

        // ------------------------------------------------------------- result helpers

        /// <summary>Standard 401 JSON (used when the auth cookie is missing or stale).</summary>
        protected ObjectResult Unauthorized()
            => new(ApiConventions.Envelope(ApiConventions.Unauthorized, "Authentication is required."))
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };

        /// <summary>
        /// 404 used both when a resource doesn't exist and when the caller lacks access,
        /// matching the existing app's behaviour (don't leak which case it was).
        /// </summary>
        protected ObjectResult ResourceNotFound()
            => new(ApiConventions.Envelope(ApiConventions.NotFound, "The requested resource was not found."))
            {
                StatusCode = StatusCodes.Status404NotFound
            };

        protected ObjectResult Validation(string message, string? field = null, string? detail = null)
        {
            Dictionary<string, string[]>? details = null;
            if (field != null)
            {
                details = new Dictionary<string, string[]> { [field] = new[] { detail ?? message } };
            }
            return new ObjectResult(ApiConventions.Envelope(ApiConventions.Validation, message, details))
            {
                StatusCode = StatusCodes.Status400BadRequest
            };
        }
    }
}
