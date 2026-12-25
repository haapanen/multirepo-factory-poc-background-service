using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using TodoArchiver;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<ArchiverOptions>(builder.Configuration.GetSection("Archiver"));
builder.Services.AddServiceDiscovery();
builder.Services
    .AddHttpClient("api", (services, client) =>
    {
        client.BaseAddress = services.GetRequiredService<IOptions<ArchiverOptions>>().Value.ApiUrl;
        client.Timeout = TimeSpan.FromSeconds(10);
    })
    .AddServiceDiscovery();
builder.Services.AddHostedService<ArchiverWorker>();

builder.Logging.AddOpenTelemetry(o => o.IncludeFormattedMessage = true);
var otel = builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddHttpClientInstrumentation())
    .WithMetrics(m => m.AddHttpClientInstrumentation());
if (builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] is { Length: > 0 }) otel.UseOtlpExporter();

builder.Build().Run();
