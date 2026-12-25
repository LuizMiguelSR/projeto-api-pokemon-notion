using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Security;
using PokemonNotionApi.Models;
using PokemonNotionApi.Options;
using PokemonNotionApi.Services;
using IPNetwork = System.Net.IPNetwork;

namespace PokemonNotionApi.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    public const string MemberPolicy = "Member";
    public const string AdminPolicy = "Admin";
    public const string PublicRateLimit = "Public";
    public const string AuthRateLimit = "Auth";
    public const string MutationsRateLimit = "Mutations";
    public const string SearchRateLimit = "Search";

    public static IServiceCollection AddApplicationOptions(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<AppOptions>(config.GetSection(AppOptions.SectionName));
        services.Configure<DatabaseOptions>(config.GetSection(DatabaseOptions.SectionName));
        services.Configure<LigaPokemonOptions>(config.GetSection(LigaPokemonOptions.SectionName));
        services.Configure<SecurityOptions>(config.GetSection(SecurityOptions.SectionName));
        services.Configure<TcgDexOptions>(config.GetSection(TcgDexOptions.SectionName));
        services.Configure<ObsidianLogOptions>(config.GetSection(ObsidianLogOptions.SectionName));
        services.Configure<ObsidianImportOptions>(config.GetSection(ObsidianImportOptions.SectionName));
        services.AddOptions<AutomaticSyncOptions>()
            .Bind(config.GetSection(AutomaticSyncOptions.SectionName))
            .Validate(o => double.IsFinite(o.IntervalHours) && o.IntervalHours > 0 && o.IntervalHours <= 8760,
                "AutomaticSync:IntervalHours must be greater than zero and at most 8760.")
            .ValidateOnStart();
        return services;
    }

    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddSingleton<IOperationLog, ObsidianLogService>();
        services.AddSingleton<ILoggerProvider, ObsidianErrorLoggerProvider>();
        services.AddSingleton<UserDataProtector>();
        services.AddSingleton<Database>();
        services.AddSingleton<IUserRepository, UserRepository>();
        services.AddSingleton<ICatalogRepository, CatalogRepository>();
        services.AddSingleton<ICustomBinderRepository, CustomBinderRepository>();
        services.AddSingleton<IInviteRepository, InviteRepository>();
        services.AddSingleton<IRatingRepository, RatingRepository>();
        services.AddSingleton<SeasonalThemeService>();
        services.AddSingleton<ISessionRepository, SessionRepository>();
        services.AddSingleton<SessionService>();
        services.AddSingleton<IMessageRepository, MessageRepository>();
        services.AddSingleton<Realtime.LiveConnections>();
        services.AddSingleton<Realtime.LiveNotifier>();
        services.AddSignalR(o =>
        {
            o.MaximumReceiveMessageSize = 4 * 1024; // o navegador só manda "li a conversa X"
            o.EnableDetailedErrors = false;
        });
        services.AddSingleton<IReportRepository, ReportRepository>();
        services.AddSingleton<CardPriceHistoryRepository>();
        services.AddSingleton<BackgroundJobService>();
        services.AddTransient<ScraplingPageFetcher>();
        services.AddHttpClient<LigaPokemonScraperService>();
        services.AddHttpClient<SetArtworkService>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddHttpClient<TcgDexImportService>(c => c.Timeout = TimeSpan.FromSeconds(90));
        services.AddHostedService<SetArtworkBackfillService>();
        services.AddScoped<PriceUpdateService>();
        services.AddScoped<ObsidianCardImportService>();
        services.AddHostedService<AutomaticSyncService>();
        services.AddSingleton<NewCardSignal>();
        services.AddHostedService<NewCardPriceService>();
        return services;
    }

    public static IServiceCollection AddWebSecurity(this IServiceCollection services, IConfiguration config, IHostEnvironment environment)
    {
        // Chaves que protegem cookies e o state do OAuth: precisam sobreviver a reinícios do container,
        // senão todo mundo é deslogado e convites em andamento quebram.
        var dataProtection = services.AddDataProtection().SetApplicationName("Fichario");
        if (config["DataProtection:KeysDirectory"] is { Length: > 0 } keysDirectory)
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));

        // Cookie das mensagens entre páginas (TempData): só HTTP, mesmo site, nome com __Host- em produção.
        services.Configure<CookieTempDataProviderOptions>(options =>
        {
            options.Cookie.Name = CookieName(environment, "Fichario.Msg");
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.Cookie.IsEssential = true;
        });

        // Antiforgery em todo POST/PUT/DELETE de controllers (forms e fetch com o header).
        services.Configure<MvcOptions>(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = CookieName(environment, "Fichario.Csrf");
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.HeaderName = "RequestVerificationToken";
        });

        services.AddCors(options =>
        {
            var origins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
            options.AddDefaultPolicy(policy => policy
                .WithOrigins(origins)
                .WithMethods("GET", "POST")
                .WithHeaders("Content-Type", "RequestVerificationToken"));
        });

        services.AddHsts(options =>
        {
            options.MaxAge = TimeSpan.FromDays(365);
            options.IncludeSubDomains = true;
        });

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto;
            // Configure ForwardedHeaders:KnownNetworks (ex.: "172.16.0.0/12") para aceitar X-Forwarded-For
            // só do seu proxy. Sem isso, qualquer cliente pode forjar o IP e driblar o rate limit.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var network in config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
                options.KnownIPNetworks.Add(IPNetwork.Parse(network));
            // O X-Forwarded-Host também só pode ser um endereço do site.
            if (config["AllowedHosts"] is { Length: > 0 } hosts && hosts != "*")
                options.AllowedHosts = hosts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        });

        return services.AddRateLimits(config).AddAuth(config, environment);
    }

    /// <summary>Limite geral por IP. Roda antes do roteamento; os limites por rota ficam em AddRateLimits.</summary>
    public static IApplicationBuilder UseGlobalRateLimit(this WebApplication app)
    {
        var permit = app.Configuration.GetValue("RateLimiting:Global:PermitLimit", 300);
        return app.UseRateLimiter(new RateLimiterOptions
        {
            GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c =>
                RateLimitPartition.GetSlidingWindowLimiter(Ip(c), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = permit,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0
                })),
            OnRejected = RejectAsync
        });
    }

    private static string Ip(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static async ValueTask RejectAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { error = "rate_limit_exceeded", message = "Muitas requisições. Tente de novo em instantes." },
            cancellationToken);
    }

    private static IServiceCollection AddRateLimits(this IServiceCollection services, IConfiguration config)
    {
        var publicPermit = config.GetValue("RateLimiting:Public:PermitLimit", 60);
        var publicWindow = config.GetValue("RateLimiting:Public:WindowSeconds", 60);

        return services.AddRateLimiter(options =>
        {
            options.AddPolicy(PublicRateLimit, c => RateLimitPartition.GetFixedWindowLimiter(Ip(c),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = publicPermit,
                    Window = TimeSpan.FromSeconds(publicWindow),
                    QueueLimit = 0
                }));
            options.AddPolicy(AuthRateLimit, c => RateLimitPartition.GetFixedWindowLimiter(Ip(c),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy(MutationsRateLimit, c => RateLimitPartition.GetSlidingWindowLimiter(
                c.User.GetUserId()?.ToString() ?? Ip(c),
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 120,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0
                }));

            // Busca consulta a TCGdex: limite próprio por usuário.
            options.AddPolicy(SearchRateLimit, c => RateLimitPartition.GetFixedWindowLimiter(
                c.User.GetUserId()?.ToString() ?? Ip(c),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

            options.OnRejected = RejectAsync;
        });
    }

    private static IServiceCollection AddAuth(this IServiceCollection services, IConfiguration config, IHostEnvironment environment)
    {
        var adminEmails = OwnerEmails(config);

        static bool IsApi(HttpRequest r) => r.Path.StartsWithSegments("/api");

        services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                options.LoginPath = "/entrar";
                options.AccessDeniedPath = "/acesso-negado";
                options.Cookie.Name = CookieName(environment, "Fichario.Auth");
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax; // Lax é necessário para o retorno do OAuth.
                // Em produção só via HTTPS; no ambiente local (http://localhost) o cookie precisa funcionar sem TLS.
                options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromDays(14);
                options.SlidingExpiration = true;
                options.Events.OnRedirectToLogin = context =>
                {
                    if (IsApi(context.Request)) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    else context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    if (IsApi(context.Request)) context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    else context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = ValidatePrincipalAsync;
            })
            .AddGoogle(GoogleDefaults.AuthenticationScheme, options =>
            {
                options.ClientId = config["Authentication:Google:ClientId"] ?? string.Empty;
                options.ClientSecret = config["Authentication:Google:ClientSecret"] ?? string.Empty;
                options.AccessDeniedPath = "/acesso-negado";
                options.Events.OnTicketReceived = context => SignInFromGoogleAsync(context, adminEmails);
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(MemberPolicy, p => p.RequireAuthenticatedUser().RequireClaim(ClaimsPrincipalExtensions.UserIdClaim))
            .AddPolicy(AdminPolicy, p => p.RequireAuthenticatedUser().RequireClaim(ClaimsPrincipalExtensions.UserIdClaim).RequireRole(Roles.Admin));

        return services;
    }

    public const string InviteItem = "fichario.invite";

    /// <summary>E-mails de administrador da configuração: entram sem convite e não podem ser banidos nem excluídos.</summary>
    public static HashSet<string> OwnerEmails(IConfiguration config) =>
        (config.GetSection("Authentication:AdminEmails").Get<string[]>() ?? [])
            .Concat(config.GetSection("Authentication:AllowedEmails").Get<string[]>() ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Fora do desenvolvimento os cookies usam o prefixo __Host-: o navegador só aceita com Secure, Path=/
    /// e sem Domain, então um subdomínio não consegue sobrescrever nem ler o cookie.
    /// </summary>
    public static string CookieName(IHostEnvironment environment, string name) =>
        environment.IsDevelopment() ? name : "__Host-" + name;

    /// <summary>Cria/atualiza o usuário (dados criptografados) e monta um cookie só com id, nome e papel.</summary>
    private static async Task SignInFromGoogleAsync(TicketReceivedContext context, HashSet<string> adminEmails)
    {
        var google = context.Principal!;
        var subject = google.FindFirstValue(ClaimTypes.NameIdentifier);
        var email = google.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email))
        {
            context.Response.Redirect("/acesso-negado");
            context.HandleResponse();
            return;
        }

        // O código do convite vem do /convite/{code}, guardado no state (criptografado) do desafio OAuth.
        string? invite = null;
        if (context.Properties?.Items.TryGetValue(InviteItem, out var code) == true && code is not null &&
            InviteRepository.CodePattern().IsMatch(code))
            invite = code;

        var users = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
        var result = await users.SignInFromGoogleAsync(
            subject, email, google.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            adminEmails.Contains(email), invite, context.HttpContext.RequestAborted);

        if (result.Status != SignInStatus.Ok)
        {
            var reason = result.Status switch
            {
                SignInStatus.InviteRequired => "convite",
                SignInStatus.InviteInvalid => "convite-invalido",
                _ => "bloqueado"
            };
            context.Response.Redirect($"/acesso-negado?motivo={reason}");
            context.HandleResponse();
            return;
        }
        var account = result.Account!;
        var services = context.HttpContext.RequestServices;

        context.Properties!.IsPersistent = true; // cookie de até 14 dias sem uso; a sessão no servidor vale no máximo 30
        context.Principal = await services.GetRequiredService<SessionService>()
            .StartAsync(context.HttpContext, account, context.HttpContext.RequestAborted);

        // Conta de administrador entrando sem nenhuma carta: traz as cartas do cofre do Obsidian automaticamente.
        if (adminEmails.Contains(email))
            await services.GetRequiredService<ObsidianCardImportService>()
                .StartAutoImportIfEmptyAsync(account.Id, context.HttpContext.RequestAborted);
    }

    /// <summary>Usuário bloqueado ou com papel alterado é atualizado em até 1 minuto, sem esperar o cookie expirar.</summary>
    private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        var userId = context.Principal?.GetUserId();
        if (userId is null)
        {
            context.RejectPrincipal();
            return;
        }

        var services = context.HttpContext.RequestServices;

        // Sessão revogada (sair, "encerrar sessões", ban, exclusão) ou vencida: derruba o cookie.
        var sessionId = SessionService.CurrentSessionId(context.Principal!);
        if (sessionId is null || !await services.GetRequiredService<SessionService>().IsValidAsync(userId.Value, sessionId.Value))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        var access = await services.GetRequiredService<IMemoryCache>().GetOrCreateAsync($"access:{userId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            return await services.GetRequiredService<IUserRepository>().GetAccessAsync(userId.Value, CancellationToken.None);
        });

        if (access is not { Active: true })
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        if (!context.Principal!.IsInRole(access.Value.Role))
        {
            var identity = (ClaimsIdentity)context.Principal.Identity!;
            foreach (var claim in identity.FindAll(ClaimTypes.Role).ToList()) identity.RemoveClaim(claim);
            identity.AddClaim(new Claim(ClaimTypes.Role, access.Value.Role));
            context.ShouldRenew = true;
        }
    }
}
