using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Services;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

[Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
[Route("colecoes")]
public sealed class ColecoesController(ICatalogRepository catalog) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var sets = await catalog.GetSetProgressAsync(User.GetUserId(), cancellationToken);
        return View(new CollectionsViewModel
        {
            Series = sets.GroupBy(s => s.Set.Series).ToList()
        });
    }

    [HttpGet("{setId}")]
    public async Task<IActionResult> Detalhe(string setId, CancellationToken cancellationToken)
    {
        if (!TcgDexImportService.SetIdPattern().IsMatch(setId)) return NotFound();
        var set = await catalog.GetSetAsync(setId, cancellationToken);
        if (set is null) return NotFound();

        var userId = User.GetUserId()!.Value;
        return View(new BinderViewModel
        {
            Set = set,
            Slots = await catalog.GetBinderAsync(setId, userId, cancellationToken),
            Share = await catalog.GetShareAsync(userId, setId, cancellationToken),
            Editable = true
        });
    }
}
