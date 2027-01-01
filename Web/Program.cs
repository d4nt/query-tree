using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using QueryTree.Managers;
using QueryTree.Models;
using QueryTree.Services;
using QueryTree;
using System;
using System.Linq;
using System.Threading.Tasks;
using QueryTree.Api;
using Hangfire.SQLite;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Optional local overrides (git-ignored): above appsettings*.json, below environment
// variables and the command line.
HostConfiguration.AddUserSettings(builder.Configuration, builder.Environment.ContentRootPath);

builder.Services.Configure<CustomizationConfiguration>(builder.Configuration.GetSection("Customization"));
builder.Services.Configure<PasswordsConfiguration>(builder.Configuration.GetSection("Passwords"));

switch (builder.Configuration.GetValue<QueryTree.Enums.DataStoreType>("Customization:DataStore"))
{
    case QueryTree.Enums.DataStoreType.MSSqlServer:
        // Its own context type, so it gets the SQL Server migrations (Web/Migrations/SqlServer).
        builder.Services.AddDbContext<ApplicationDbContext, SqlServerApplicationDbContext>(options =>
            SqlServerApplicationDbContext.Configure(options, builder.Configuration.GetConnectionString("DefaultConnection")));
        builder.Services.AddHangfire(x =>
            x.UseSqlServerStorage(builder.Configuration.GetConnectionString("DefaultConnection"))
        );
        break;

    default:
        builder.Services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));
        builder.Services.AddHangfire(x =>
            x.UseSQLiteStorage(builder.Configuration.GetConnectionString("DefaultConnection"))
        );
        break;
}

// Data protection keys (sign-in cookie, anti-forgery tokens, reset / confirmation links): a fixed
// application name, kept in DataProtection:KeysFolder when it's set. See docs/security.md.
var dataProtectionKeysFolder = HostConfiguration.AddQueryTreeDataProtection(
    builder.Services, builder.Configuration, builder.Environment.ContentRootPath);

builder.Services.AddIdentity<ApplicationUser, IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// The sign-in cookie (Identity's application cookie is the only authentication scheme).
// The values are documented in docs/security.md; keep the two in step.
// Browsers that hit a protected page while signed out are sent to the SPA's login page
// (it honours ?returnUrl= for local paths). JSON API calls get a 401 instead (see below).
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/";
    options.ReturnUrlParameter = "returnUrl"; // the name the SPA's login page reads (Identity's default is ReturnUrl)
    options.Cookie.HttpOnly = true;            // not readable from JavaScript
    options.Cookie.SameSite = SameSiteMode.Lax;
    // Secure whenever the request is HTTPS. Behind a TLS-terminating proxy the app must be told
    // the original scheme (ASPNETCORE_FORWARDEDHEADERS_ENABLED=true), or the cookie isn't marked Secure.
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    // A sign-in lasts 14 days, renewed while it's in use. Without "remember me" the cookie is
    // also dropped when the browser closes.
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
});

// How often a signed-in cookie is re-checked against the account's security stamp: a password
// change or reset, or "Sign out everywhere", signs the account's other sessions out within this time.
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.FromMinutes(5);
});

builder.Services.AddAntiforgery(options =>
{
    // SPA + cookie auth pattern: the anti-forgery token is delivered in the XSRF-TOKEN
    // cookie and sent back by the client in the X-XSRF-TOKEN request header.
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = "XSRF-TOKEN";
    options.Cookie.HttpOnly = true;
});

builder.Services.Configure<IdentityOptions>(options =>
{
    // Password settings (Identity's defaults also require an upper-case letter, a lower-case
    // letter, a digit and a symbol). Documented in docs/security.md.
    options.Password.RequiredLength = 8;

    // Lockout settings: 10 wrong passwords in a row lock the account for 30 minutes (the
    // sign-in actions pass lockoutOnFailure: true).
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(30);
    options.Lockout.MaxFailedAccessAttempts = 10;

    // User settings
    options.User.RequireUniqueEmail = true;
});
// Add services to the container. Only API controllers (the UI is the React SPA), but
// AddControllersWithViews rather than AddControllers: the view-features services include the
// filter behind [AutoValidateAntiforgeryToken] (ApiV1Controller). There are no views.
builder.Services.AddControllersWithViews();

// [ApiController] auto-400s (e.g. malformed JSON bodies) use the standard API error envelope.
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var details = context.ModelState
            .Where(kvp => kvp.Value.Errors.Count > 0)
            .ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Errors.Select(e => e.ErrorMessage).ToArray());
        return new Microsoft.AspNetCore.Mvc.ObjectResult(
            ApiConventions.Envelope(ApiConventions.Validation, "One or more validation errors occurred.", details))
        {
            StatusCode = StatusCodes.Status400BadRequest
        };
    };
});

// Per-client-IP limits on the anonymous sign-in endpoints (RateLimiting:* settings, see
// AuthRateLimiting and docs/security.md). Rejections are a 429 in the API error envelope.
builder.Services.AddAuthRateLimiting(builder.Configuration);

// The OpenAPI document for /api/v1 (Web/Api/ApiOpenApi.cs; served in Development, see docs/api.md).
builder.Services.AddQueryTreeOpenApi();

// Unhandled exceptions on /api become the standard API error JSON.
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

// Add application services.
// A singleton: it remembers which reports were just emailed, so a scheduled job that several
// Hangfire workers pick up at once (Hangfire.SQLite does that) sends one email, not one per worker.
builder.Services.AddSingleton<IEmailSenderService, EmailSenderService>();
builder.Services.AddTransient<IEmailSender, EmailSender>();
builder.Services.AddTransient<IPasswordManager, PasswordManager>(); // Allows controllers to set/get/delete database credentials
builder.Services.AddSingleton<EmailTemplateRenderer>();
builder.Services.AddTransient<IScheduledEmailManager, ScheduledEmailManager>();
builder.Services.AddTransient<ScheduleManager>();
builder.Services.AddTransient<IOrganisationInviteManager, OrganisationInviteManager>();
builder.Services.AddTransient<DbManager>();
builder.Services.AddScoped<DatabaseAccessManager>();
builder.Services.AddScoped<InvitationManager>();
builder.Services.AddScoped<AccountEmails>();
builder.Services.AddMemoryCache();

// The Hangfire server sends scheduled reports. It runs by default; set RunHangfire=false on
// instances that shouldn't process jobs (jobs run once whichever instance picks them up).
// It is a hosted service, so it only starts with app.Run() (not under design-time tooling
// such as `dotnet ef`, which stops at Build()).
if (HostConfiguration.RunHangfire(builder.Configuration))
{
    builder.Services.AddHangfireServer(options => HostConfiguration.ConfigureHangfireServer(options, builder.Configuration));
}
var app = builder.Build();

HostConfiguration.WarnIfKeysFolderOpen(dataProtectionKeysFolder,
    app.Services.GetService<ILoggerFactory>()?.CreateLogger("QueryTree.DataProtection"));
PrivacyLink.WarnIfRejected(
    app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<CustomizationConfiguration>>().Value,
    app.Services.GetService<ILoggerFactory>()?.CreateLogger("QueryTree.Customization"));

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetService<ApplicationDbContext>();
    // A database from the legacy QueryTree (own 2017-2018 migrations) is first brought in
    // line with the current Initial migration; see docs/upgrading.md.
    LegacySchemaUpgrade.BridgeIfLegacy(context, scope.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger("QueryTree.LegacySchemaUpgrade"));
    context.Database.Migrate();
}
// Configure the HTTP request pipeline.
{
    // Unhandled exceptions are routed through the registered IExceptionHandler services
    // (ApiExceptionHandler returns the standard error JSON for /api requests).
    app.UseExceptionHandler(errorApp =>
    {
        errorApp.Run(async context =>
        {
            var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
            if (exceptionFeature?.Error != null)
            {
                foreach (var handler in context.RequestServices.GetServices<IExceptionHandler>())
                {
                    if (await handler.TryHandleAsync(context, exceptionFeature.Error, context.RequestAborted))
                        return;
                }
            }
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsync("An unexpected error occurred.");
        });
    });
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    if (!app.Environment.IsDevelopment())
    {
        app.UseHsts();
    }
}

// Sub-folder hosting (Customization:BaseUri, e.g. "/reports"): links, redirects and the
// SPA's <base href> are generated under that prefix. A reverse proxy may forward requests
// with the prefix stripped (the original behaviour) or intact; both work.
var baseUri = builder.Configuration.GetValue<string>("Customization:BaseUri")?.TrimEnd('/');
if (!String.IsNullOrWhiteSpace(baseUri))
{
    var pathBase = new PathString(baseUri.StartsWith('/') ? baseUri : "/" + baseUri);
    app.Use((context, next) =>
    {
        if (context.Request.Path.StartsWithSegments(pathBase, out var remaining))
        {
            context.Request.Path = remaining.HasValue ? remaining : new PathString("/");
        }
        context.Request.PathBase = pathBase;
        return next();
    });
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();
// After UseRouting, so the endpoints' [EnableRateLimiting] policies are known.
app.UseRateLimiter();
app.UseAuthentication();

// API requests (JSON clients) get a 401 JSON response when unauthenticated instead of
// the cookie handler's redirect to the login page.
// Endpoints marked [AllowAnonymous] (antiforgery, settings, auth flows) are let through.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") &&
        context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() == null &&
        context.User.Identity?.IsAuthenticated != true)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(ApiConventions.ErrorJson(ApiConventions.Unauthorized, "Authentication is required."));
        return;
    }
    await next();
});

app.UseAuthorization();
// No Hangfire dashboard: it is install-wide (every organisation's jobs, with trigger/delete
// buttons) and QueryTree has no install-wide admin to give it to. Schedule status is shown
// per report through GET /api/v1/queries/{id}/schedule.
// The JSON API controllers (/api/v1/..., attribute-routed). There are no server-rendered pages.
app.MapControllers();
// The OpenAPI document describing them, by default only in Development (OpenApi:Enabled).
// Anonymous like /settings: it describes the API, not anyone's data.
if (ApiOpenApi.Enabled(app.Environment, app.Configuration))
{
    app.MapOpenApi(ApiOpenApi.DocumentPath).AllowAnonymous();
}

// The React SPA (built into wwwroot/) is the UI: "/" and every other path that isn't an
// API route or static file serves its index.html, and the client router takes it from there.
// index.html gets a <base href> for Customization:BaseUri (see SpaIndex).
// Unknown /api paths are a JSON 404 in the standard error envelope, not the SPA's page.
app.Map("api/{**rest}", async context =>
{
    context.Response.StatusCode = StatusCodes.Status404NotFound;
    context.Response.ContentType = "application/json";
    await context.Response.WriteAsync(ApiConventions.ErrorJson(ApiConventions.NotFound, "There is no such API endpoint."));
});
app.MapFallback("{*path:nonfile}", context => SpaIndex.WriteAsync(context, app.Environment));
app.Run();
