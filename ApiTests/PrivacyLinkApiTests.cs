using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using QueryTree.Api;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>The optional privacy/terms link of the sign-in pages (Customization:PrivacyLinkUrl/Text).</summary>
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class PrivacyLinkApiTests
    {
        private static async Task<JsonObject> SettingsAsync(string url, string text)
        {
            using var factory = new QueryTreeFactory(b => b
                .UseSetting("Customization:PrivacyLinkUrl", url)
                .UseSetting("Customization:PrivacyLinkText", text));
            return await factory.CreateDefaultClient().GetFromJsonAsync<JsonObject>("/api/v1/settings");
        }

        [Fact]
        public async Task Settings_ByDefault_HaveNoLink()
        {
            using var factory = new QueryTreeFactory();

            var settings = await factory.CreateDefaultClient().GetFromJsonAsync<JsonObject>("/api/v1/settings");

            Assert.True(settings.ContainsKey("privacyLinkUrl"));
            Assert.Null(settings["privacyLinkUrl"]);
            Assert.Null(settings["privacyLinkText"]);
        }

        [Fact]
        public async Task Settings_ExposeTheConfiguredLink()
        {
            var settings = await SettingsAsync("https://example.com/legal", "Privacy and terms");

            Assert.Equal("https://example.com/legal", settings["privacyLinkUrl"]!.GetValue<string>());
            Assert.Equal("Privacy and terms", settings["privacyLinkText"]!.GetValue<string>());
        }

        [Fact]
        public async Task Settings_RejectedAddress_HasNoLink_AndTheAppStillStarts()
        {
            var settings = await SettingsAsync("javascript:alert(1)", "Privacy and terms");

            Assert.Null(settings["privacyLinkUrl"]);
            Assert.Null(settings["privacyLinkText"]);
        }

        [Theory]
        [InlineData("https://example.com/privacy")]
        [InlineData("HTTP://example.com/privacy?lang=en#data")]
        [InlineData("/privacy.html")]
        [InlineData("legal/privacy.html")]
        [InlineData("/privacy?from=http://a.example")]
        public void Url_AcceptsHttpAndRelativeAddresses(string url)
        {
            Assert.Equal(url, PrivacyLink.Url(new CustomizationConfiguration { PrivacyLinkUrl = $" {url} " }));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("javascript:alert(1)")]
        [InlineData(" JavaScript:alert(1)")]
        [InlineData("java\tscript:alert(1)")]
        [InlineData("java\nscript:alert(1)")]
        [InlineData("\u0001javascript:alert(1)")]
        [InlineData("data:text/html,hello")]
        [InlineData("file:///etc/passwd")]
        [InlineData("mailto:privacy@example.com")]
        [InlineData("https://")]
        [InlineData("/\\example.com")]
        [InlineData("//example.com/privacy")]
        public void Url_RejectsAnythingElse(string url)
        {
            Assert.Null(PrivacyLink.Url(new CustomizationConfiguration { PrivacyLinkUrl = url }));
        }

        [Theory]
        [InlineData(null, "Privacy policy")]
        [InlineData(" ", "Privacy policy")]
        [InlineData(" Terms ", "Terms")]
        public void Text_HasADefault(string text, string expected)
        {
            Assert.Equal(expected, PrivacyLink.Text(new CustomizationConfiguration { PrivacyLinkUrl = "/privacy.html", PrivacyLinkText = text }));
        }
    }
}
