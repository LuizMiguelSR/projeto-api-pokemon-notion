using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Services;

namespace PokemonNotionApi.Controllers;

/// <summary>
/// Login local sem Google, para desenvolvimento. Responde 404 fora de Development
/// ou quando DevAuth:Enabled não é true.
/// </summary>
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class DevController(
    IWebHostEnvironment environment,
    IConfiguration configuration,
    IUserRepository users,
    ICatalogRepository catalog,
    BackgroundJobService jobs,
    Infrastructure.Security.SessionService sessions) : Controller
{
    private bool Enabled => environment.IsDevelopment() && configuration.GetValue<bool>("DevAuth:Enabled");

    /// <summary>
    /// Sem parâmetros: entra como "Dev Local" (admin). Com ?as=nome simula outra conta Google comum
    /// (mesma regra de convite da produção: conta nova precisa de ?convite=código).
    /// </summary>
    [HttpGet("dev/login")]
    public async Task<IActionResult> Login(string? @as, string? convite, CancellationToken cancellationToken)
    {
        if (!Enabled) return NotFound();

        var simulated = @as is { Length: >= 2 and <= 20 } && @as.All(char.IsAsciiLetterOrDigit);
        var result = simulated
            ? await users.SignInFromGoogleAsync($"dev-{@as}", $"{@as}@localhost", $"Teste {@as}", isAdmin: false,
                convite is not null && InviteRepository.CodePattern().IsMatch(convite) ? convite : null, cancellationToken)
            : await users.SignInFromGoogleAsync("dev-local", "dev@localhost", "Dev Local", isAdmin: true, null, cancellationToken);
        if (result.Status != Models.SignInStatus.Ok)
            return Redirect("/acesso-negado?motivo=" + result.Status switch
            {
                Models.SignInStatus.InviteRequired => "convite",
                Models.SignInStatus.InviteInvalid => "convite-invalido",
                _ => "bloqueado"
            });
        var account = result.Account!;
        var principal = await sessions.StartAsync(HttpContext, account, cancellationToken);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = true });

        // Banco vazio: importa uma coleção de exemplo para já ter o que ver.
        var seed = configuration["DevAuth:SeedSetId"];
        if (!string.IsNullOrWhiteSpace(seed) && TcgDexImportService.SetIdPattern().IsMatch(seed) &&
            (await catalog.GetSetProgressAsync(null, cancellationToken)).Count == 0 && jobs.Running("import-set") is null)
        {
            jobs.Start("import-set", (services, progress, ct) =>
                services.GetRequiredService<TcgDexImportService>().ImportSetAsync(seed, progress, ct));
            TempData["Flash"] = $"Importando a coleção {seed} da TCGdex. Atualize a página em alguns segundos.";
            return Redirect("/admin");
        }

        return Redirect("/colecoes");
    }
}
