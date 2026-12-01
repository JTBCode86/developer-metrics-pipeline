using Amazon.Extensions.NETCore.Setup;
using Amazon.S3;
using Amazon.SQS;
using DataLake.Internal.Application;
using DataLake.Internal.Infrastructure.Queue;
using DataLake.Internal.Infrastructure.Storage;
using Prometheus;
using OpenTelemetry.Trace;
using Pipeline.Tracing;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(45));
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddDefaultAWSOptions(builder.Configuration.GetAWSOptions());
builder.Services.AddAWSService<IAmazonSQS>();
builder.Services.AddSingleton<IAmazonS3>(_ =>
{
    var config = new AmazonS3Config { ForcePathStyle = true };
    var serviceUrl = builder.Configuration["AWS:ServiceURL"];
    if (!string.IsNullOrWhiteSpace(serviceUrl))
        config.ServiceURL = serviceUrl;
    else
        config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(builder.Configuration["AWS:Region"] ?? "us-east-1");

    return new AmazonS3Client(config);
});
builder.Services.AddSingleton<IDataLakeStorage, S3DataLakeStorage>();
builder.Services.AddSingleton<WriteEventToDataLakeUseCase>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
    .AddPipelineSource()
    .AddOtlpExporter());

using var metricServer = new MetricServer(port: 8080);
metricServer.Start();

builder.Build().Run();
