using System;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;

namespace QueryTree.Api
{
    /// <summary>
    /// Configuration defaults the web host applies on top of WebApplication.CreateBuilder:
    /// the optional <c>usersettings.json</c> override and the <c>RunHangfire</c> switch.
    /// </summary>
    public static class HostConfiguration
    {
        public const string UserSettingsFile = "usersettings.json";
        public const string RunHangfireKey = "RunHangfire";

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
    }
}
