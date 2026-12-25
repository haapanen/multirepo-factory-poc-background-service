using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace TodoArchiver.Tests;

public class ArchiverWorkerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Archives_only_todos_completed_long_enough_ago()
    {
        var api = new FakeApi(Todo(1, completedAgo: 60), Todo(2, completedAgo: 5), Todo(3, completedAgo: null));

        await RunUntil(api, () => api.Lists >= 3);

        Assert.Equal([1], api.Archived.Distinct());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task A_todo_deleted_or_reopened_meanwhile_does_not_block_the_next_one(HttpStatusCode status)
    {
        var api = new FakeApi(Todo(1, completedAgo: 60), Todo(2, completedAgo: 60)) { ArchiveStatus = id => id == 1 ? status : HttpStatusCode.NoContent };

        await RunUntil(api, () => api.Archived.Contains(2));
    }

    [Fact]
    public async Task Tries_again_after_the_API_was_unavailable()
    {
        var api = new FakeApi(Todo(1, completedAgo: 60)) { FailingLists = 2 };

        await RunUntil(api, () => api.Archived.Contains(1));

        Assert.True(api.Lists > 2);
    }

    // The API will stop sending the deprecated title.
    [Fact]
    public async Task Archives_and_logs_a_todo_that_has_text_but_no_title()
    {
        var api = new FakeApi("""{"id":1,"text":"buy milk","createdAt":"2026-01-01T00:00:00+00:00","completedAt":"2026-01-01T00:00:00+00:00","archivedAt":null}""");
        var logger = new ListLogger();

        await RunUntil(api, () => logger.Messages.Contains("Archived todo 1 \"buy milk\""), logger);

        Assert.Contains(1, api.Archived);
    }

    private static async Task RunUntil(FakeApi api, Func<bool> condition, ILogger<ArchiverWorker>? logger = null)
    {
        var options = new ArchiverOptions
        {
            ApiUrl = new Uri("http://api"),
            PollInterval = TimeSpan.FromMilliseconds(10),
            ArchiveAfter = TimeSpan.FromSeconds(30),
        };
        using var worker = new ArchiverWorker(api, Options.Create(options), logger ?? NullLogger<ArchiverWorker>.Instance);
        await worker.StartAsync(Ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (!condition())
            {
                // Surfaces a crash of the worker instead of waiting for the timeout.
                if (worker.ExecuteTask is { IsFaulted: true } failed) await failed;
                await Task.Delay(5, timeout.Token);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    // Written as the API sends it, so the test also covers how the worker reads the contract.
    private static string Todo(int id, int? completedAgo)
    {
        var completedAt = completedAgo is { } s ? $"\"{DateTimeOffset.UtcNow.AddSeconds(-s):O}\"" : "null";
        return $$"""{"id":{{id}},"title":"todo {{id}}","text":"todo {{id}}","createdAt":"2026-01-01T00:00:00+00:00","completedAt":{{completedAt}},"archivedAt":null}""";
    }

    private sealed class ListLogger : ILogger<ArchiverWorker>
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));
    }

    private sealed class FakeApi(params string[] todos) : HttpMessageHandler, IHttpClientFactory
    {
        private int _lists;

        public int Lists => _lists;
        public int FailingLists { get; init; }
        public Func<int, HttpStatusCode> ArchiveStatus { get; init; } = _ => HttpStatusCode.NoContent;
        public ConcurrentQueue<int> Archived { get; } = new();

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://api") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/api/todos")
            {
                if (Interlocked.Increment(ref _lists) <= FailingLists) throw new HttpRequestException("connection refused");
                return Task.FromResult(new HttpResponseMessage
                {
                    Content = new StringContent($"[{string.Join(',', todos)}]", Encoding.UTF8, "application/json"),
                });
            }
            if (request.Method == HttpMethod.Post && path.Split('/') is ["", "api", "todos", var id, "archive"])
            {
                Archived.Enqueue(int.Parse(id));
                return Task.FromResult(new HttpResponseMessage(ArchiveStatus(int.Parse(id))));
            }
            throw new InvalidOperationException($"The API has no {request.Method} {path}");
        }
    }
}
