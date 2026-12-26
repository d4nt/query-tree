using System;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace QueryTree.Api
{
    /// <summary>
    /// Configuration defaults the web host applies on top of WebApplication.CreateBuilder:
    /// the optional <c>usersettings.json</c> override, the <c>RunHangfire</c> switch and where the
    /// ASP.NET Core data protection keys are kept (<c>DataProtection:KeysFolder</c>).
    /// </summary>
    public static class HostConfiguration
    {
        public const string UserSettingsFile = "usersettings.json";
        public const string RunHangfireKey = "RunHangfire";
        public const string DataProtectionKeysFolderKey = "DataProtection:KeysFolder";

        /// <summary>
        /// The data protection application name. Fixed (rather than ASP.NET Core's default, the
        /// content root path) so servers sharing a keys folder accept each other's cookies and
        /// tokens wherever the app is installed on each.
        /// </summary>
        public const string DataProtectionApplicationName = "QueryTree";

        /// <summary>
        /// Adds <c>usersettings.json</c> from <paramref name="contentRoot"/> as an optional JSON
        /// source ranked directly above the last <c>appsettings*.json</c> source, so it overrides
        /// appsettings.json / appsettings.{Environment}.json but is itself overridden by the
        /// sources CreateBuilder adds after those (user secrets, environment variables, the
        /// command line).
        /// </summary>
        public static void AddUserSettings(IConfigurationBuilder config, string contentRoot)
        {
            var source = new JsonConfigurationSource
            {
                Path = Path.Combine(contentRoot, UserSettingsFile),
                Optional = true,
                ReloadOnChange = false,
            };
            source.ResolveFileProvider();

            var sources = config.Sources;
            int lastAppSettings = -1;
            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i] is JsonConfigurationSource json &&
                    json.Path != null &&
                    Path.GetFileName(json.Path).StartsWith("appsettings", StringComparison.OrdinalIgnoreCase))
                {
                    lastAppSettings = i;
                }
            }

            if (lastAppSettings >= 0)
            {
                sources.Insert(lastAppSettings + 1, source);
            }
            else
            {
                // No appsettings source (unusual host): rank it below environment variables
                // and the command line if they are present, else last.
                int firstOverride = sources
                    .Select((s, i) => (s, i))
                    .Where(x => x.s is Microsoft.Extensions.Configuration.EnvironmentVariables.EnvironmentVariablesConfigurationSource
                             || x.s is Microsoft.Extensions.Configuration.CommandLine.CommandLineConfigurationSource)
                    .Select(x => x.i)
                    .DefaultIfEmpty(sources.Count)
                    .First();
                sources.Insert(firstOverride, source);
            }
        }

        /// <summary>
        /// Whether this process runs the Hangfire background job server (which sends scheduled
        /// reports). On unless <c>RunHangfire</c> is set to <c>false</c> (unset or empty means on).
        /// </summary>
        public static bool RunHangfire(IConfiguration config)
        {
            string value = config[RunHangfireKey];
            if (String.IsNullOrWhiteSpace(value))
            {
                return true;
            }
            if (bool.TryParse(value.Trim(), out bool run))
            {
                return run;
            }
            throw new InvalidOperationException($"{RunHangfireKey} must be \"true\" or \"false\", not \"{value}\".");
        }

        /// <summary>
        /// One worker on the SQLite data store: Hangfire.SQLite hands a queued job to every idle
        /// worker, and the workers that skip the email (already being sent) then mark the job
        /// succeeded, so a failed send was neither retried nor shown as failed.
        /// </summary>
        public static void ConfigureHangfireServer(Hangfire.BackgroundJobServerOptions options, IConfiguration config)
        {
            if (config.GetValue<QueryTree.Enums.DataStoreType>("Customization:DataStore") != QueryTree.Enums.DataStoreType.MSSqlServer)
            {
                options.WorkerCount = 1;
            }
        }

        /// <summary>
        /// The folder named by <c>DataProtection:KeysFolder</c>, resolved against
        /// <paramref name="contentRoot"/> when relative; null when the setting is unset or empty
        /// (ASP.NET Core then keeps the keys in its default place).
        /// </summary>
        public static string DataProtectionKeysFolder(IConfiguration config, string contentRoot)
        {
            string value = config[DataProtectionKeysFolderKey];
            if (String.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            value = value.Trim();
            return Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(contentRoot, value));
        }

        /// <summary>
        /// Configures ASP.NET Core data protection (the sign-in cookie, anti-forgery tokens and
        /// Identity's reset / confirmation tokens): a fixed application name, and the keys
        /// persisted to <c>DataProtection:KeysFolder</c> when it's set. A missing folder is created
        /// owner-only (mode 0700 on Linux and macOS). The keys are not encrypted at rest; the
        /// folder's permissions protect them, as for the key file (docs/security.md).
        /// Returns the resolved keys folder, or null when the setting is unset.
        /// </summary>
        public static string AddQueryTreeDataProtection(IServiceCollection services, IConfiguration config, string contentRoot)
        {
            var dataProtection = services.AddDataProtection()
                .SetApplicationName(DataProtectionApplicationName);

            string folder = DataProtectionKeysFolder(config, contentRoot);
            if (folder != null)
            {
                dataProtection.PersistKeysToFileSystem(CreateOwnerOnlyFolder(folder));
            }
            return folder;
        }

        /// <summary>
        /// Creates <paramref name="path"/> readable, writable and listable by its owner only
        /// (mode 0700) on Linux and macOS, unless it already exists: an existing folder's
        /// permissions are left alone. Missing parent folders get the usual permissions. On
        /// Windows it takes its parent's permissions.
        /// </summary>
        internal static DirectoryInfo CreateOwnerOnlyFolder(string path)
        {
            if (Directory.Exists(path))
            {
                return new DirectoryInfo(path);
            }
            if (OperatingSystem.IsWindows())
            {
                return Directory.CreateDirectory(path);
            }
            return Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        /// <summary>
        /// Logs a warning when the keys folder can be read or written by users other than its
        /// owner (Linux and macOS). The folder isn't changed: it may be shared on purpose.
        /// </summary>
        public static void WarnIfKeysFolderOpen(string folder, ILogger logger)
        {
            if (folder == null || logger == null || OperatingSystem.IsWindows())
            {
                return;
            }
            try
            {
                var mode = File.GetUnixFileMode(folder);
                const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
                if ((mode & others) != 0)
                {
                    logger.LogWarning(
                        "The data protection keys folder {KeysFolder} can be read or written by other users. Restrict it to the account QueryTree runs as (chmod 700).",
                        folder);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Can't stat it: reading the keys will report the real problem.
            }
        }
    }
}
