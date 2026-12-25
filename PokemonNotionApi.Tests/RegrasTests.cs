using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using PokemonNotionApi.Infrastructure.Extensions;

namespace PokemonNotionApi.Tests;

/// <summary>As regras de .claude/rules que dá para conferir sem subir o site.</summary>
public sealed partial class RegrasTests
{
    // Exceções antigas; não aumente a lista.
    private static readonly string[] SqlOutsideData =
        ["Services/CardPriceHistoryRepository.cs", "Services/SeasonalThemeService.cs"];

    private static readonly string App = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "PokemonNotionApi"));

    private static string ThisFile([CallerFilePath] string path = "") => path;

    private static IEnumerable<(string Path, string Text)> Sources(string folder, string pattern) =>
        Directory.EnumerateFiles(Path.Combine(App, folder), pattern, SearchOption.AllDirectories)
            .Select(f => (Path: Path.GetRelativePath(App, f).Replace('\\', '/'), Text: File.ReadAllText(f)))
            .Where(f => !f.Path.StartsWith("bin/", StringComparison.Ordinal) && !f.Path.StartsWith("obj/", StringComparison.Ordinal));

    private static IEnumerable<MethodInfo> Actions() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.IsDefined(typeof(HttpMethodAttribute), true) || m.IsDefined(typeof(RouteAttribute), true));

    [Fact]
    public void Toda_rota_declara_quem_pode_entrar()
    {
        var open = Actions().Where(m =>
                !m.IsDefined(typeof(AuthorizeAttribute), true) && !m.IsDefined(typeof(AllowAnonymousAttribute), true) &&
                !m.DeclaringType!.IsDefined(typeof(AuthorizeAttribute), true) && !m.DeclaringType.IsDefined(typeof(AllowAnonymousAttribute), true))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}");

        Assert.Empty(open);
    }

    [Fact]
    public void Ninguem_desliga_o_antiforgery()
    {
        // A página de erro é a única exceção: ela é reexecutada para POSTs que falharam e só mostra texto.
        Assert.DoesNotContain(Actions().Where(m => m.DeclaringType != typeof(Controllers.ErroController)), m =>
            m.IsDefined(typeof(IgnoreAntiforgeryTokenAttribute), true) ||
            m.DeclaringType!.IsDefined(typeof(IgnoreAntiforgeryTokenAttribute), true));
    }

    [Fact]
    public void Sql_fica_em_Data()
    {
        var outside = Sources("", "*.cs")
            .Where(f => !f.Path.StartsWith("Data/", StringComparison.Ordinal) && f.Text.Contains("using MySqlConnector", StringComparison.Ordinal))
            .Select(f => f.Path).Except(SqlOutsideData);

        Assert.Empty(outside);
    }

    [Fact]
    public void Data_nao_conhece_a_camada_web()
    {
        Assert.DoesNotContain(Sources("Data", "*.cs"), f => WebNamespace().IsMatch(f.Text));
    }

    [Fact]
    public void Telas_nao_tem_script_nem_estilo_inline()
    {
        Assert.Empty(Sources("Views", "*.cshtml").Where(f => InlineCode().IsMatch(f.Text)).Select(f => f.Path));
        Assert.DoesNotMatch(@"\.(innerHTML|outerHTML)\s*=|insertAdjacentHTML\(", File.ReadAllText(Path.Combine(App, "wwwroot/app/site.js")));
    }

    [Theory]
    [InlineData("/colecoes", true)]
    [InlineData("/", true)]
    [InlineData("//mal.test", false)]
    [InlineData("/\\mal.test", false)]
    [InlineData("https://mal.test", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Redirecionamento_so_para_o_proprio_site(string? url, bool expected) =>
        Assert.Equal(expected, UrlSafety.IsLocalUrl(url));

    [GeneratedRegex(@"PokemonNotionApi\.(Controllers|ViewModels)|Microsoft\.AspNetCore\.(Mvc|Http)")]
    private static partial Regex WebNamespace();

    [GeneratedRegex(@"Html\.Raw\(|<style\b|<script(?![^>]*\bsrc=)|\sstyle=""|\son[a-z]+=""", RegexOptions.IgnoreCase)]
    private static partial Regex InlineCode();
}
