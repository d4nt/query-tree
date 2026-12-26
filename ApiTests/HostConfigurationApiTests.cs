using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QueryTree.Api;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Host configuration defaults: the Hangfire server runs unless RunHangfire=false, and
    /// usersettings.json (next to appsettings.json) overrides appsettings but not environment
    /// variables or the command line.
    /// </summary>
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class HostConfigurationApiTests : IDisposable
    {
        private readonly string _contentRoot;
        private QueryTreeFactory _factory;

        public HostConfigurationApiTests()
        {
            _contentRoot = Path.Combine(Path.GetTempPath(), "querytree_api_tests", "contentroot_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_contentRoot);
        }

        public void Dispose()
        {
            _factory?.Dispose();
            try { Directory.Delete(_contentRoot, recursive: true); } catch { /* best effort */ }
        }

        private static bool HasHangfireServer(IServiceProvider services)
            => services.GetServices<IHostedService>().Any(s => s.GetType().Name == "BackgroundJobServerHostedService");

        [Fact]
        public void HangfireServer_IsOff_InTheDefaultTestFactory()
        {
            _factory = new QueryTreeFactory();

            Assert.False(HasHangfireServer(_factory.Services));
        }

        [Fact]
        public async Task HangfireServer_RunsByDefault()
        {
            // Unset RunHangfire (the factory turns it off for every other test).
            _factory = new QueryTreeFactory(b => b.UseSetting(HostConfiguration.RunHangfireKey, null));

            Assert.True(HasHangfireServer(_factory.Services));

            // And it really starts: a server registers itself in the job storage.
            var monitoring = _factory.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
            var clock = Stopwatch.StartNew();
            while (monitoring.Servers().Count == 0 && clock.Elapsed < TimeSpan.FromSeconds(20))
            {
                await Task.Delay(100);
            }
            Assert.True(monitoring.Servers().Count > 0,
                $"No Hangfire server registered in storage after {clock.Elapsed.TotalSeconds:0}s.");
        }

        /// <summary>A job that always fails, counting its runs.</summary>
        public class FailingJob
        {
            public static int Runs;

            [AutomaticRetry(Attempts = 0)]
            public void Run()
            {
                System.Threading.Interlocked.Increment(ref Runs);
                throw new InvalidOperationException("job failed");
            }
        }

        [Fact]
        public async Task HangfireServer_OnSqlite_RunsAJobOnce_AndRecordsItsFailure()
        {
            // With several workers Hangfire.SQLite gives each of them the job, and one that
            // skips the email marks a failed send as succeeded.
            _factory = new QueryTreeFactory(b => b.UseSetting(HostConfiguration.RunHangfireKey, "true"));
            using var client = _factory.CreateClient();
            var storage = _factory.Services.GetRequiredService<JobStorage>();
            FailingJob.Runs = 0;

            var id = new BackgroundJobClient(storage).Enqueue<FailingJob>(j => j.Run());

            // The queue is polled every 15 seconds.
            var monitoring = storage.GetMonitoringApi();
            for (int i = 0; i < 120 && monitoring.JobDetails(id).History.All(h => h.StateName != "Failed"); i++)
            {
                await Task.Delay(500);
            }
            await Task.Delay(500); // any other worker would have run it by now

            Assert.Equal(1, FailingJob.Runs);
            Assert.Equal("Failed", monitoring.JobDetails(id).History.First().StateName);
        }

        [Fact]
        public void HangfireServer_RunHangfireFalse_TurnsItOff()
        {
            _factory = new QueryTreeFactory(b => b.UseSetting(HostConfiguration.RunHangfireKey, "false"));

            Assert.False(HasHangfireServer(_factory.Services));
        }

        [Fact]
        public async Task UserSettings_OverrideAppSettings()
        {
            File.WriteAllText(Path.Combine(_contentRoot, "appsettings.json"),
                "{ \"Customization\": { \"SystemName\": \"FromAppSettings\", \"SystemLogo\": \"/logo-from-appsettings.png\" } }");
            File.WriteAllText(Path.Combine(_contentRoot, HostConfiguration.UserSettingsFile),
                "{ \"Customization\": { \"SystemName\": \"FromUserSettings\" } }");
            _factory = new QueryTreeFactory(b => b.UseContentRoot(_contentRoot));

            var settings = await _factory.CreateDefaultClient().GetFromJsonAsync<JsonObject>("/api/v1/settings");

            Assert.Equal("FromUserSettings", settings.GetValue<string>("systemName"));
            Assert.Equal("/logo-from-appsettings.png", settings.GetValue<string>("systemLogo"));
        }

        [Fact]
        public async Task UserSettings_AreOptional()
        {
            File.WriteAllText(Path.Combine(_contentRoot, "appsettings.json"),
                "{ \"Customization\": { \"SystemName\": \"FromAppSettings\" } }");
            _factory = new QueryTreeFactory(b => b.UseContentRoot(_contentRoot));

            var settings = await _factory.CreateDefaultClient().GetFromJsonAsync<JsonObject>("/api/v1/settings");

            Assert.Equal("FromAppSettings", settings.GetValue<string>("systemName"));
        }

        [Fact]
        public void UserSettings_RankAboveAppSettings_BelowEnvironmentAndCommandLine()
        {
            File.WriteAllText(Path.Combine(_contentRoot, "appsettings.json"),
                "{ \"A\": \"appsettings\", \"B\": \"appsettings\", \"C\": \"appsettings\", \"D\": \"appsettings\" }");
            File.WriteAllText(Path.Combine(_contentRoot, "appsettings.Development.json"),
                "{ \"A\": \"appsettings.Development\", \"B\": \"appsettings.Development\" }");
            File.WriteAllText(Path.Combine(_contentRoot, HostConfiguration.UserSettingsFile),
                "{ \"B\": \"usersettings\", \"C\": \"usersettings\", \"D\": \"usersettings\" }");

            // The order WebApplication.CreateBuilder adds its sources in.
            string prefix = "QTTEST_" + Guid.NewGuid().ToString("N") + "_";
            Environment.SetEnvironmentVariable(prefix + "C", "environment");
            try
            {
                var config = new ConfigurationBuilder()
                    .AddJsonFile(Path.Combine(_contentRoot, "appsettings.json"), optional: true)
                    .AddJsonFile(Path.Combine(_contentRoot, "appsettings.Development.json"), optional: true)
                    .AddEnvironmentVariables(prefix)
                    .AddCommandLine(new[] { "--D=commandline" });

                HostConfiguration.AddUserSettings(config, _contentRoot);
                var built = config.Build();

                Assert.Equal("appsettings.Development", built["A"]);
                Assert.Equal("usersettings", built["B"]);
                Assert.Equal("environment", built["C"]);
                Assert.Equal("commandline", built["D"]);
            }
            finally
            {
                Environment.SetEnvironmentVariable(prefix + "C", null);
            }
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("true", true)]
        [InlineData("True", true)]
        [InlineData("false", false)]
        [InlineData("False", false)]
        [InlineData(" true ", true)]
        [InlineData("   ", true)]
        public void RunHangfire_DefaultsToTrue(string value, bool expected)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { [HostConfiguration.RunHangfireKey] = value })
                .Build();

            Assert.Equal(expected, HostConfiguration.RunHangfire(config));
        }

        [Theory]
        [InlineData("1")]
        [InlineData("yes")]
        [InlineData("off")]
        [InlineData("tru")]
        public void RunHangfire_InvalidValue_Throws(string value)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { [HostConfiguration.RunHangfireKey] = value })
                .Build();

            var ex = Assert.Throws<InvalidOperationException>(() => HostConfiguration.RunHangfire(config));
            Assert.Contains(HostConfiguration.RunHangfireKey, ex.Message);
        }
    }
}
