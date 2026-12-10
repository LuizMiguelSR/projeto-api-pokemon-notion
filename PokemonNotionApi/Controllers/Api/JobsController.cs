using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Services;

namespace PokemonNotionApi.Controllers.Api;

[ApiController]
[Route("api/jobs")]
[Authorize(Policy = ServiceCollectionExtensions.AdminPolicy)]
public sealed class JobsController(BackgroundJobService jobs) : ControllerBase
{
    [HttpGet("{jobId}")]
    public IActionResult Get(string jobId)
    {
        var job = jobs.Get(jobId);
        return job is null
            ? NotFound(new { error = "job_not_found" })
            : Ok(new { job.Id, job.Name, job.State, job.Processed, job.Total, job.Percent, job.Message });
    }
}
