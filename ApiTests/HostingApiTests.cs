using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using QueryTree.Api;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The SPA's index.html is served for client routes with a &lt;base href&gt; matching
    /// Customization:BaseUri, so the SPA works at "/" and under a sub-folder.
    /// </summary>
    public class HostingApiTests : IDisposable
    {
        private const string Index = "<!doctype html><html><head><meta charset=\"UTF-8\" /><script type=\"module\" src=\"./assets/index.js\"></script></head><body></body></html>";

        private readonly string _webRoot;
        private QueryTreeFactory _factory;

        public HostingApiTests()
        {
            _webRoot = Path.Combine(Path.GetTempPath(), "querytree_api_tests", "webroot_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_webRoot);
            File.WriteAllText(Path.Combine(_webRoot, "index.html"), Index);
        }

        public void Dispose()
        {
            _factory?.Dispose();
            try { Directory.Delete(_webRoot, recursive: true); } catch { /* best effort */ }
        }

        private HttpClient Client(string baseUri)
        {
            _factory = new QueryTreeFactory(b =>
            {
                b.UseSetting("Customization:BaseUri", baseUri);
                b.UseWebRoot(_webRoot);
            });
            return _factory.CreateDefaultClient();
        }

        [Fact]
        public async Task ClientRoute_AtSiteRoot_HasRootBase()
        {
            using var response = await Client("").GetAsync("/databases/42");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            string html = await response.Content.ReadAsStringAsync();
            Assert.Contains("<base href=\"/\" />", html);
            Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        }

        [Theory]
        [InlineData("/databases/42")]          // a proxy that strips the prefix
        [InlineData("/reports/databases/42")]  // or forwards it intact
        [InlineData("/reports")]
        public async Task ClientRoute_UnderBaseUri_HasPrefixedBase(string path)
        {
            using var response = await Client("/reports/").GetAsync(path);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("<base href=\"/reports/\" />", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Api_UnderBaseUri_StillAnswers()
        {
            using var response = await Client("/reports").GetAsync("/reports/api/v1/settings");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("systemName", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public void InjectBase_EncodesThePathAndKeepsTheDocument()
        {
            string html = SpaIndex.InjectBase("<html><HEAD lang=\"en\"><title>x</title></HEAD></html>", new PathString("/a\"b"));
            Assert.Equal("<html><HEAD lang=\"en\">\n    <base href=\"/a&quot;b/\" /><title>x</title></HEAD></html>", html);
            Assert.Equal("<p>no head</p>", SpaIndex.InjectBase("<p>no head</p>", PathString.Empty));
        }
    }
}
