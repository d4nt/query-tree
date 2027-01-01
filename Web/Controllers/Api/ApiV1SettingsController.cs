using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Read-only application settings the SPA needs to render itself:
    /// branding (white-label name/logo/CSS) and feature flags.
    /// Anonymous so the login page can pick up the site name before sign-in.
    /// Only non-sensitive configuration values are exposed.
    /// </summary>
    [Tags("Session")]
    [ApiController]
    public sealed class ApiV1SettingsController : ControllerBase
    {
        private readonly CustomizationConfiguration _customization;

        public ApiV1SettingsController(IOptions<CustomizationConfiguration> customization)
        {
            _customization = customization.Value;
        }

        [HttpGet("/api/v1/settings")]
        [AllowAnonymous]
        [ProducesResponseType<SettingsDto>(StatusCodes.Status200OK)]
        public IActionResult Settings()
        {
            return Ok(new SettingsDto(
                _customization?.SystemName ?? "QueryTree",
                _customization?.SystemLogo,
                _customization?.ExtraCSS,
                _customization?.AllowAdvancedQuery ?? true,
                PrivacyLink.Url(_customization),
                PrivacyLink.Text(_customization)));
        }
    }
}
