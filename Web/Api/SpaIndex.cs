using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace QueryTree.Api
{
    /// <summary>
    /// Serves the SPA's index.html for client routes, with a <c>&lt;base href&gt;</c> for the
    /// path the app is hosted under (<c>Customization:BaseUri</c>, i.e. <c>Request.PathBase</c>).
    /// The SPA is built with relative asset URLs and reads that element to find its API and
    /// router base, so one build works at "/" and under a sub-folder such as "/reports".
    /// </summary>
    public static class SpaIndex
    {
        private static readonly Regex Head = new("<head[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static async Task WriteAsync(HttpContext context, IWebHostEnvironment env)
        {
            var file = env.WebRootFileProvider.GetFileInfo("index.html");
            if (!file.Exists)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                await context.Response.WriteAsync("The QueryTree frontend has not been built (run `npm run build:deploy` in Web/Client).");
                return;
            }

            string html;
            using (var reader = new StreamReader(file.CreateReadStream()))
            {
                html = await reader.ReadToEndAsync();
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            // Always revalidate: it references the current build's hashed assets.
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.WriteAsync(InjectBase(html, context.Request.PathBase));
        }

        public static string InjectBase(string html, PathString pathBase)
        {
            string href = WebUtility.HtmlEncode(pathBase.Value?.TrimEnd('/') ?? string.Empty) + "/";
            var match = Head.Match(html);
            if (!match.Success) return html;
            return html.Insert(match.Index + match.Length, $"\n    <base href=\"{href}\" />");
        }
    }
}
