using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Controllers;

/// <summary>Cadastro fechado: cada usuário gera links de convite, de uso único, válidos por 7 dias.</summary>
public sealed class ConvitesController(IInviteRepository invites, IUserRepository users) : Controller
{
    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [HttpGet("convites")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new InvitesViewModel
        {
            Invites = await invites.ListAsync(User.GetUserId()!.Value, cancellationToken),
            NewLink = TempData["InviteLink"] as string
        });

    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    [HttpPost("convites")]
    public async Task<IActionResult> Criar(CancellationToken cancellationToken)
    {
        var code = await invites.CreateAsync(User.GetUserId()!.Value, cancellationToken);
        if (code is null)
            TempData["Flash"] = $"Você já tem {IInviteRepository.MaxPendingPerUser} convites pendentes. Cancele algum ou espere usarem.";
        else
            TempData["InviteLink"] = $"{Request.Scheme}://{Request.Host}/convite/{code}";
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [EnableRateLimiting(ServiceCollectionExtensions.MutationsRateLimit)]
    [HttpPost("convites/{id:guid}/cancelar")]
    public async Task<IActionResult> Cancelar(Guid id, CancellationToken cancellationToken)
    {
        TempData["Flash"] = await invites.RevokeAsync(id, User.GetUserId()!.Value, cancellationToken)
            ? "Convite cancelado."
            : "Esse convite já foi usado ou não existe.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Página que o convidado abre. Não revela nada além do nome curto de quem convidou.</summary>
    [AllowAnonymous]
    [EnableRateLimiting(ServiceCollectionExtensions.AuthRateLimit)]
    [HttpGet("convite/{code}")]
    public async Task<IActionResult> Abrir(string code, CancellationToken cancellationToken)
    {
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow, noai, noimageai";
        Response.Headers["Referrer-Policy"] = "no-referrer"; // o código não vaza para o Google no Referer
        if (User.GetUserId() is not null) return LocalRedirect("/colecoes");

        var inviter = InviteRepository.CodePattern().IsMatch(code)
            ? await invites.GetPendingInviterAsync(code, cancellationToken)
            : null;
        if (inviter is null) return LocalRedirect("/acesso-negado?motivo=convite-invalido");

        return View(new InviteLandingViewModel
        {
            Code = code,
            InviterName = await users.GetPublicNameAsync(inviter.Value, cancellationToken) ?? "Um colecionador"
        });
    }
}
