using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

[AllowAnonymous]
public sealed class HomeController(ICatalogRepository catalog, IUserRepository users, IRatingRepository ratings) : Controller
{
    [HttpGet("/")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        // Ranking dos fichários compartilhados (coleção e personalizados) pela nota em estrelas.
        var topRated = new List<(Models.RankedBinder, string)>();
        foreach (var binder in await ratings.GetTopAsync(8, cancellationToken))
            topRated.Add((binder, await users.GetPublicNameAsync(binder.OwnerId, cancellationToken) ?? "Colecionador"));

        if (userId is null)
            return View(new HomeViewModel { TopRated = topRated });

        var owned = await catalog.GetOwnedCardsAsync(userId.Value, cancellationToken);
        var sets = await catalog.GetSetProgressAsync(userId, cancellationToken);
        return View(new HomeViewModel
        {
            IsSignedIn = true,
            Sets = sets.OrderByDescending(s => s.Owned).ToList(),
            TopRated = topRated,
            TotalOwned = owned.Sum(o => o.Quantity),
            TotalValue = owned.Sum(o => o.Value),
            TopCards = owned.Where(o => o.Card.ImageUrl is not null)
                .OrderByDescending(o => new[] { o.Card.PriceNormal, o.Card.PriceFoil, o.Card.PriceReverse }.Max() ?? 0)
                .Take(6).ToList()
        });
    }

    [HttpGet("/regras")]
    public IActionResult Regras() => View();
}
