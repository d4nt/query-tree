using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;
using QueryTree.Managers;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The templates in Web/EmailTemplates and how EmailTemplateRenderer fills them in. The report
    /// email's own route is covered in ScheduleApiTests.
    /// </summary>
    public class EmailTemplateTests
    {
        private static readonly Dictionary<string, string> Values = new Dictionary<string, string>
        {
            ["{sender}"] = "boss@example.com",
            ["{url}"] = "https://qt.example.com/register?email=a%40b.com&x=1",
            ["{reportname}"] = "Sales <b>& more</b> {editurl}",
            ["{editurl}"] = "https://qt.example.com/reports/7",
        };

        private static readonly string[] Names =
        {
            "ScheduledReport",
            "InviteNewUser", "InviteExistingUser",
            "InviteNewOrganisationUser", "InviteExistingOrganisationUser",
        };

        public static IEnumerable<object[]> TemplateNames => Names.Select(n => new object[] { n });

        private static string TemplateFolder(QueryTreeFactory factory) =>
            Path.Combine(factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "EmailTemplates");

        private static QueryTreeFactory Factory(string name = "Acme & Co", string logo = "/images/querytree_logo.png") =>
            new QueryTreeFactory(b => b
                .UseSetting("Customization:SystemName", name)
                .UseSetting("Customization:SystemLogo", logo));

        private static BodyBuilder Render(QueryTreeFactory factory, string template) =>
            factory.Services.GetRequiredService<EmailTemplateRenderer>().Render(template, Values);

        [Fact]
        public void Templates_LoadNothingFromTheNetwork_AndHaveBothVariants()
        {
            using var factory = Factory();
            var files = Directory.GetFiles(TemplateFolder(factory));

            Assert.Equal(
                Names.SelectMany(n => new[] { n + ".html", n + ".txt" }).OrderBy(n => n, StringComparer.Ordinal),
                files.Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
            foreach (var file in files)
            {
                var content = File.ReadAllText(file);
                Assert.DoesNotContain("querytreeapp.com", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("amazonaws", content, StringComparison.OrdinalIgnoreCase);
                // Links come from placeholders and the image from {logo}: no address is written in.
                Assert.DoesNotContain("http", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("<img", content, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Theory]
        [MemberData(nameof(TemplateNames))]
        public void Render_FillsEveryPlaceholder_InBothVariants(string template)
        {
            using var factory = Factory();

            var body = Render(factory, template);

            // The report name contains a literal "{editurl}", which must stay as typed.
            foreach (var part in new[] { body.TextBody, body.HtmlBody })
            {
                Assert.DoesNotMatch(@"\{[a-z]+\}", part.Replace("{editurl}", ""));
            }
            Assert.Contains("Acme & Co", body.TextBody);
            Assert.Contains("Acme &amp; Co", body.HtmlBody);
            Assert.DoesNotContain("QueryTree", body.TextBody + body.HtmlBody);

            if (template == "ScheduledReport")
            {
                Assert.Contains("Sales <b>& more</b> {editurl}", body.TextBody);
                Assert.Contains("Sales &lt;b&gt;&amp; more&lt;/b&gt; {editurl}", body.HtmlBody);
                Assert.Contains("https://qt.example.com/reports/7", body.TextBody);
                Assert.Contains("href=\"https://qt.example.com/reports/7\"", body.HtmlBody);
            }
            else
            {
                Assert.Contains("boss@example.com", body.TextBody);
                Assert.Contains("boss@example.com", body.HtmlBody);
                Assert.Contains("https://qt.example.com/register?email=a%40b.com&x=1", body.TextBody);
                Assert.Contains("href=\"https://qt.example.com/register?email=a%40b.com&amp;x=1\"", body.HtmlBody);
            }
        }

        [Fact]
        public void Render_EmbedsTheLogoInTheMessage()
        {
            using var factory = Factory();

            var body = Render(factory, "ScheduledReport");

            var image = Assert.IsAssignableFrom<MimePart>(Assert.Single(body.LinkedResources));
            Assert.Equal("image/png", image.ContentType.MimeType);
            Assert.False(image.IsAttachment);
            var src = Assert.Single(Regex.Matches(body.HtmlBody, "<img src=\"([^\"]*)\"")).Groups[1].Value;
            Assert.Equal("cid:" + image.ContentId, src);
        }

        [Theory]
        [InlineData("")]
        [InlineData("https://cdn.example.com/logo.png")] // on another site: not fetched, not linked
        [InlineData("/images/no-such-file.png")]
        [InlineData("/images/logo.svg")]
        public void Render_WithoutAnEmbeddableLogo_ShowsTheNameAlone(string logo)
        {
            using var factory = Factory(logo: logo);

            var body = Render(factory, "ScheduledReport");

            Assert.Empty(body.LinkedResources);
            Assert.DoesNotContain("<img", body.HtmlBody);
            Assert.DoesNotContain("{logo}", body.HtmlBody);
            Assert.Contains("Acme &amp; Co", body.HtmlBody);
        }

        [Fact]
        public void Render_WithNoSystemName_SaysQueryTree()
        {
            using var factory = Factory(name: "");

            Assert.Contains("join QueryTree!", Render(factory, "InviteNewOrganisationUser").TextBody);
        }

        [Theory]
        [InlineData(false, "Sign up")]
        [InlineData(true, "Accept invitation")]
        public void InviteEmail_HasTextAndHtml_FromTheMatchingTemplate(bool registered, string button)
        {
            var mail = new CapturingSender();
            using var factory = new QueryTreeFactory(b => b.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(mail);
            }));
            using var scope = factory.Services.CreateScope();

            scope.ServiceProvider.GetRequiredService<IOrganisationInviteManager>()
                .SendInviteEmail("boss@example.com", "new@example.com", registered, "https://qt.example.com/invitations");

            var message = Assert.Single(mail.Messages);
            Assert.Contains(">" + button + "</a>", message.HtmlBody);
            Assert.Contains("href=\"https://qt.example.com/invitations\"", message.HtmlBody);
            Assert.Contains("because boss@example.com invited you", message.HtmlBody);
            Assert.Contains("https://qt.example.com/invitations", message.TextBody);
            Assert.Empty(message.Attachments);
        }

        private sealed class CapturingSender : IEmailSender
        {
            public List<MimeMessage> Messages { get; } = new List<MimeMessage>();
            public void SendMail(MimeMessage message) => Messages.Add(message);
            public void SendMail(string to, string subject, string body) => throw new NotSupportedException();
        }
    }
}
