using System.Collections.Concurrent;

namespace PokemonNotionApi.Services;

public sealed class BackgroundJobService(IServiceScopeFactory scopeFactory, IOperationLog operationLog, ILogger<BackgroundJobService> logger)
{
    private readonly ConcurrentDictionary<string, BackgroundJobStatus> _jobs = new(StringComparer.OrdinalIgnoreCase);

    public BackgroundJobStatus Start(string name, Func<IServiceProvider, IProgress<JobProgress>, CancellationToken, Task<object>> work)
    {
        var job = new BackgroundJobStatus
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            State = "running",
            StartedAt = DateTimeOffset.UtcNow
        };

        _jobs[job.Id] = job;

        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var progress = new Progress<JobProgress>(value =>
                {
                    job.Processed = value.Processed;
                    job.Total = value.Total;
                    job.Message = value.Message;
                });
                var result = await work(scope.ServiceProvider, progress, CancellationToken.None);
                job.Result = result;
                job.Processed = job.Total ?? job.Processed;
                job.Message = "Processamento finalizado.";
                job.State = "completed";
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Background job {JobId} failed.", job.Id);
                job.State = "failed";
                job.Message = "O job terminou com erro.";
                job.Error = new
                {
                    type = ex.GetType().Name,
                    message = ex.Message
                };
            }
            finally
            {
                job.FinishedAt = DateTimeOffset.UtcNow;
                await operationLog.WriteAsync(LogTitle(job.Name), job.State == "completed", new
                {
                    job = job.Name,
                    job.State,
                    job.StartedAt,
                    job.FinishedAt,
                    job.Message,
                    job.Result,
                    job.Error
                });
            }
        });

        return job;
    }

    private static string LogTitle(string name) => name switch
    {
        "update-prices" => "Sincronizacao",
        "import-set" => "Importacao",
        "import-obsidian" => "Importacao Obsidian",
        _ => name
    };

    public IReadOnlyList<BackgroundJobStatus> Recent(int count) =>
        _jobs.Values.OrderByDescending(j => j.StartedAt).Take(count).ToList();

    /// <summary>Evita disparar duas vezes o mesmo tipo de job ao mesmo tempo.</summary>
    public BackgroundJobStatus? Running(string name) =>
        _jobs.Values.FirstOrDefault(j => j.Name == name && j.State == "running");

    public BackgroundJobStatus? Get(string id)
    {
        return _jobs.TryGetValue(id, out var job) ? job : null;
    }
}

public sealed class BackgroundJobStatus
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string State { get; set; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int? Processed { get; set; }
    public int? Total { get; set; }
    public string? Message { get; set; }
    public int? Percent => Total is > 0 && Processed.HasValue
        ? Math.Clamp((int)Math.Round((double)Processed.Value / Total.Value * 100), 0, 100)
        : null;
    public object? Result { get; set; }
    public object? Error { get; set; }
}

public sealed record JobProgress(int Processed, int Total, string? Message = null);
