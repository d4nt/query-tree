using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>
    /// Fills in the templates in <c>EmailTemplates/</c> (<c>name.html</c> + <c>name.txt</c>). Besides
    /// the caller's values, every template can use <c>{systemname}</c> (Customization:SystemName) and,
    /// in HTML, <c>{logo}</c> (Customization:SystemLogo). The logo travels inside the message, so
    /// reading an email never loads anything from the network.
    /// </summary>
    public sealed class EmailTemplateRenderer
    {
        private const string LogoPlaceholder = "{logo}";
        private static readonly Regex Placeholder = new Regex(@"\{[a-z]+\}", RegexOptions.CultureInvariant);

        private readonly IWebHostEnvironment _env;
        private readonly CustomizationConfiguration _customization;

        public EmailTemplateRenderer(IWebHostEnvironment env, IOptions<CustomizationConfiguration> customization)
        {
            _env = env;
            _customization = customization.Value;
        }

        /// <summary>
        /// The message body (text and HTML) with placeholders replaced; callers can add attachments.
        /// <paramref name="values"/> is keyed by placeholder, braces included, and holds plain text:
        /// it is HTML-encoded for the HTML part.
        /// </summary>
        public BodyBuilder Render(string templateName, IReadOnlyDictionary<string, string> values)
        {
            var all = new Dictionary<string, string>(values)
            {
                ["{systemname}"] = string.IsNullOrWhiteSpace(_customization.SystemName) ? "QueryTree" : _customization.SystemName
            };

            var folder = Path.Combine(_env.ContentRootPath, "EmailTemplates");
            var text = File.ReadAllText(Path.Combine(folder, templateName + ".txt"));
            var html = File.ReadAllText(Path.Combine(folder, templateName + ".html"));

            var builder = new BodyBuilder { TextBody = Fill(text, all, value => value) };
            var logo = html.Contains(LogoPlaceholder) ? EmbedLogo(builder) : "";
            builder.HtmlBody = Fill(html.Replace(LogoPlaceholder, logo), all, WebUtility.HtmlEncode);
            return builder;
        }

        /// <summary>One pass, so a value that itself looks like a placeholder is left as typed.</summary>
        private static string Fill(string template, Dictionary<string, string> values, Func<string, string> encode) =>
            Placeholder.Replace(template, m => values.TryGetValue(m.Value, out var value) ? encode(value ?? "") : m.Value);

        /// <summary>
        /// Attaches the logo inline and returns its img tag. Empty when the logo is not a PNG, JPEG
        /// or GIF file in wwwroot (a URL on another site, an SVG, which most mail clients don't
        /// show, or a missing file): the email then shows the name alone.
        /// </summary>
        private string EmbedLogo(BodyBuilder builder)
        {
            var path = _customization.SystemLogo;
            if (string.IsNullOrWhiteSpace(path) || path.Contains("//"))
            {
                return "";
            }

            var contentType = MimeTypes.GetMimeType(path);
            if (contentType != "image/png" && contentType != "image/jpeg" && contentType != "image/gif")
            {
                return "";
            }

            var file = _env.WebRootFileProvider.GetFileInfo(path);
            if (!file.Exists)
            {
                return "";
            }

            using var stream = file.CreateReadStream();
            var image = builder.LinkedResources.Add("logo" + Path.GetExtension(path), stream, ContentType.Parse(contentType));
            image.ContentId = MimeUtils.GenerateMessageId();
            // alt is empty because the system name is written next to it.
            return $"<img src=\"cid:{image.ContentId}\" alt=\"\" height=\"40\" style=\"height:40px; width:auto; border:0; vertical-align:middle; margin-right:12px;\">";
        }
    }
}
