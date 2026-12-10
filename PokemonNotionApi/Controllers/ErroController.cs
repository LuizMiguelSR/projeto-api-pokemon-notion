using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

[AllowAnonymous]
[IgnoreAntiforgeryToken] // a página de erro é reexecutada também para POSTs que falharam
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class ErroController : Controller
{
    [Route("erro")]
    public IActionResult Index(int? code)
    {
        var status = code is >= 400 and < 600 ? code.Value : 500;
        var originalPath = HttpContext.Features.Get<IStatusCodeReExecuteFeature>()?.OriginalPath
            ?? HttpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path;

        // Respostas de API continuam sem HTML.
        if (originalPath?.StartsWith("/api", StringComparison.OrdinalIgnoreCase) == true)
            return StatusCode(status);

        Response.StatusCode = status;
        return View(new ErrorViewModel { StatusCode = status });
    }
}
