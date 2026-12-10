using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Infrastructure.Extensions;

namespace PokemonNotionApi.Controllers;

[ApiController]
[AllowAnonymous]
[EnableRateLimiting(ServiceCollectionExtensions.PublicRateLimit)]
public sealed class HealthController : ControllerBase
{
    [HttpGet("health")]
    public IActionResult Get() => Ok(new { status = "healthy", checkedAt = DateTimeOffset.UtcNow });
}
