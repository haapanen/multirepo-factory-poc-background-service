using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace TodoArchiver;

public class ArchiverOptions
{
    public required Uri ApiUrl { get; set; }
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan ArchiveAfter { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Archives todos that have been completed for a while, so the active list stays short.</summary>
public class ArchiverWorker(IHttpClientFactory clients, IOptions<ArchiverOptions> options, ILogger<ArchiverWorker> logger)
    : BackgroundService
{
    private record TodoItem(int Id, string Title, DateTimeOffset? CompletedAt);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Archiving todos {Delay} after completion", options.Value.ArchiveAfter);

        using var timer = new PeriodicTimer(options.Value.PollInterval);
        do
        {
            try
            {
                await ArchiveCompletedAsync(stoppingToken);
            }
            // The API may be restarting; try again on the next tick.
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Could not reach the API: {Error}", e.Message);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ArchiveCompletedAsync(CancellationToken ct)
    {
        var api = clients.CreateClient("api");
        var cutoff = DateTimeOffset.UtcNow - options.Value.ArchiveAfter;
        var todos = await api.GetFromJsonAsync<TodoItem[]>("/api/todos", ct) ?? [];

        foreach (var todo in todos.Where(t => t.CompletedAt <= cutoff))
        {
            using var response = await api.PostAsync($"/api/todos/{todo.Id}/archive", null, ct);

            // Deleted or reopened since we listed it.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict) continue;

            response.EnsureSuccessStatusCode();
            logger.LogInformation("Archived todo {Id} \"{Title}\"", todo.Id, todo.Title);
        }
    }
}
