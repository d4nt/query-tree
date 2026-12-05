using System;
using System.Globalization;
using System.Threading;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace QueryTree.Api
{
    /// <summary>
    /// Per-client-IP rate limits on the anonymous sign-in endpoints (login, register,
    /// forgot / reset password), using ASP.NET Core's built-in rate limiter.
    ///
    /// Each endpoint has its own fixed window, configured under <c>RateLimiting:Auth:{Endpoint}</c>
    /// with <c>PermitLimit</c> (requests allowed per window; 0 turns that limit off) and
    /// <c>WindowSeconds</c>. <c>RateLimiting:Enabled=false</c> turns every limit off.
    /// A rejected request is a 429 in the API error envelope with a <c>Retry-After</c> header.
    /// Documented in docs/security.md; keep the defaults below in step with it.
    ///
    /// Counters are kept in memory, per app instance. The client is identified by
    /// <c>HttpContext.Connection.RemoteIpAddress</c>: behind a reverse proxy, enable forwarded
    /// headers (ASPNETCORE_FORWARDEDHEADERS_ENABLED=true) or every client shares the proxy's address.
    /// </summary>
    public static class AuthRateLimiting
    {
        public const string SectionName = "RateLimiting";

        public const string LoginPolicy = "auth-login";
        public const string RegisterPolicy = "auth-register";
        public const string ForgotPasswordPolicy = "auth-forgot-password";
        public const string ResetPasswordPolicy = "auth-reset-password";

        /// <summary>One endpoint's fixed-window limit.</summary>
        public sealed record Limit(int PermitLimit, int WindowSeconds);

        /// <summary>Defaults applied when the configuration doesn't set a value.</summary>
        public static readonly Limit DefaultLogin = new(10, 60);
        public static readonly Limit DefaultRegister = new(5, 600);
        public static readonly Limit DefaultForgotPassword = new(5, 600);
        public static readonly Limit DefaultResetPassword = new(10, 600);

        /// <summary>Reads one endpoint's limit (<c>RateLimiting:Auth:{name}</c>), or null when it is off.</summary>
        public static Limit Read(IConfiguration config, string name, Limit defaults)
        {
            var root = config.GetSection(SectionName);
            if (!ReadBool(root, "Enabled", true))
            {
                return null;
            }
            var section = root.GetSection("Auth").GetSection(name);
            int permits = ReadInt(section, "PermitLimit", defaults.PermitLimit, min: 0);
            int window = ReadInt(section, "WindowSeconds", defaults.WindowSeconds, min: 1);
            return permits == 0 ? null : new Limit(permits, window);
        }

        public static IServiceCollection AddAuthRateLimiting(this IServiceCollection services, IConfiguration config)
        {
            var login = Read(config, "Login", DefaultLogin);
            var register = Read(config, "Register", DefaultRegister);
            var forgot = Read(config, "ForgotPassword", DefaultForgotPassword);
            var reset = Read(config, "ResetPassword", DefaultResetPassword);

            return services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = WriteRejectionAsync;

                AddPolicy(options, LoginPolicy, login);
                AddPolicy(options, RegisterPolicy, register);
                AddPolicy(options, ForgotPasswordPolicy, forgot);
                AddPolicy(options, ResetPasswordPolicy, reset);
            });
        }

        private static void AddPolicy(RateLimiterOptions options, string policy, Limit limit)
        {
            // A switched-off limit stays registered (the endpoints name the policy) but never limits.
            options.AddPolicy(policy, context =>
            {
                string key = ClientKey(context);
                if (limit == null)
                {
                    return RateLimitPartition.GetNoLimiter(key);
                }
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit.PermitLimit,
                    Window = TimeSpan.FromSeconds(limit.WindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
        }

        /// <summary>The partition key: the client's IPv4 address, or the /64 prefix of an IPv6 address.</summary>
        internal static string ClientKey(HttpContext context)
        {
            var ip = context.Connection.RemoteIpAddress;
            if (ip == null)
            {
                return "unknown";
            }
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                // A client typically owns a whole /64: key on the prefix so it can't dodge the limit.
                var bytes = ip.GetAddressBytes();
                Array.Clear(bytes, 8, 8);
                return new System.Net.IPAddress(bytes).ToString() + "/64";
            }
            return ip.ToString();
        }

        private static async System.Threading.Tasks.ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
        {
            var response = context.HttpContext.Response;
            int retryAfter = 60;
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan wait))
            {
                retryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
            }
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
            response.ContentType = "application/json";
            await response.WriteAsync(
                ApiConventions.ErrorJson(ApiConventions.RateLimited, "Too many attempts. Wait a few minutes and try again."),
                cancellationToken);
        }

        private static int ReadInt(IConfigurationSection section, string key, int fallback, int min)
        {
            string value = section[key];
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }
            if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= min)
            {
                return parsed;
            }
            throw new InvalidOperationException($"{section.Path}:{key} must be a whole number of at least {min}, not \"{value}\".");
        }

        private static bool ReadBool(IConfigurationSection section, string key, bool fallback)
        {
            string value = section[key];
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }
            if (bool.TryParse(value.Trim(), out bool parsed))
            {
                return parsed;
            }
            throw new InvalidOperationException($"{section.Path}:{key} must be \"true\" or \"false\", not \"{value}\".");
        }
    }
}
