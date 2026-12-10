using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Infrastructure.Extensions;

namespace PokemonNotionApi.Controllers;

[EnableRateLimiting(ServiceCollectionExtensions.AuthRateLimit)]
public sealed class ContaController : Controller
{
    [AllowAnonymous]
    [HttpGet("entrar")]
    public IActionResult Entrar(string? returnUrl)
    {
        if (User.GetUserId() is not null) return LocalRedirect(UrlSafety.IsLocalUrl(returnUrl) ? returnUrl! : "/colecoes");
        ViewData["ReturnUrl"] = UrlSafety.IsLocalUrl(returnUrl) ? returnUrl : "/colecoes";
        return View();
    }

    [AllowAnonymous]
    [HttpGet("auth/login")]
    public IActionResult Login(string? returnUrl, string? convite)
    {
        var properties = new AuthenticationProperties { RedirectUri = UrlSafety.IsLocalUrl(returnUrl) ? returnUrl : "/colecoes" };
        // O código vai no state do OAuth (protegido pelo Data Protection) e é conferido no retorno do Google.
        if (convite is not null && InviteRepository.CodePattern().IsMatch(convite))
            properties.Items[ServiceCollectionExtensions.InviteItem] = convite;
        return Challenge(properties, GoogleDefaults.AuthenticationScheme);
    }

    [Authorize]
    [HttpPost("auth/logout")]
    public async Task<IActionResult> Logout([FromServices] SessionService sessions, CancellationToken cancellationToken)
    {
        // Revoga no servidor: o cookie, mesmo copiado antes, não vale mais.
        if (User.GetUserId() is { } userId && SessionService.CurrentSessionId(User) is { } sessionId)
            await sessions.RevokeAsync(userId, sessionId, cancellationToken);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return LocalRedirect("/");
    }

    [AllowAnonymous]
    [HttpGet("acesso-negado")]
    public IActionResult AcessoNegado(string? motivo)
    {
        ViewData["Motivo"] = motivo is "convite" or "convite-invalido" or "bloqueado" ? motivo : null;
        return View();
    }

    /// <summary>Onde estou logado: lista as sessões ativas e permite encerrar.</summary>
    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [HttpGet("conta/sessoes")]
    public async Task<IActionResult> Sessoes([FromServices] ISessionRepository store, CancellationToken cancellationToken) =>
        View(new ViewModels.SessionsViewModel
        {
            Sessions = await store.ListActiveAsync(User.GetUserId()!.Value, cancellationToken),
            CurrentSessionId = SessionService.CurrentSessionId(User)
        });

    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [HttpPost("conta/sessoes/{id:guid}/encerrar")]
    public async Task<IActionResult> EncerrarSessao(Guid id, [FromServices] SessionService sessions, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId()!.Value;
        var revoked = await sessions.RevokeAsync(userId, id, cancellationToken);
        if (id == SessionService.CurrentSessionId(User))
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return LocalRedirect("/");
        }
        TempData["Flash"] = revoked ? "Sessão encerrada. Aquele aparelho precisa entrar de novo." : "Essa sessão já tinha acabado.";
        return RedirectToAction(nameof(Sessoes));
    }

    [Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
    [HttpPost("conta/sessoes/encerrar-outras")]
    public async Task<IActionResult> EncerrarOutras([FromServices] SessionService sessions, CancellationToken cancellationToken)
    {
        var ended = await sessions.RevokeAllAsync(User.GetUserId()!.Value, SessionService.CurrentSessionId(User), cancellationToken);
        TempData["Flash"] = ended == 0 ? "Não havia outras sessões." : $"{ended} {(ended == 1 ? "sessão encerrada" : "sessões encerradas")}. Só este aparelho continua logado.";
        return RedirectToAction(nameof(Sessoes));
    }

    [AllowAnonymous]
    [HttpGet("cookies")]
    public IActionResult Cookies() => View();
}
