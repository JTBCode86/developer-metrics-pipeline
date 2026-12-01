using Amazon.Extensions.NETCore.Setup;
using Amazon.SQS;
using Processor.Internal.Application;
using Processor.Internal.Domain;
using Processor.Internal.Infrastructure.Queue;
using Prometheus;
using OpenTelemetry.Trace;
using Pipeline.Tracing;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(45));
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddDefaultAWSOptions(builder.Configuration.GetAWSOptions());
builder.Services.AddAWSService<IAmazonSQS>();
builder.Services.AddSingleton<EventProcessorService>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
    .AddAspNetCoreInstrumentation(options => options.Filter = context => context.Request.Path != "/metrics")
    .AddPipelineSource()
    .AddOtlpExporter());

var app = builder.Build();
app.MapMetrics();
app.Run();