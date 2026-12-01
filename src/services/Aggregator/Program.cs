using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Extensions.NETCore.Setup;
using Amazon.S3;
using Amazon.SQS;
using Amazon.SQS.Model;
using Aggregator.Internal.Application;
using Aggregator.Internal.Infrastructure.Queue;
using Aggregator.Internal.Infrastructure.Persistence;
using Aggregator.Internal.Infrastructure.Storage;
using Aggregator.Observability;
using Aggregator.Security;
using Prometheus;
using OpenTelemetry.Trace;
using Pipeline.Tracing;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(45));
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddDefaultAWSOptions(builder.Configuration.GetAWSOptions());
builder.Services.AddAWSService<IAmazonDynamoDB>();
builder.Services.AddAWSService<IAmazonSQS>();
builder.Services.AddSingleton<DynamoDeveloperMetricsRepository>();
builder.Services.AddSingleton<IDeveloperMetricsRepository>(sp => sp.GetRequiredService<DynamoDeveloperMetricsRepository>());
builder.Services.AddSingleton<IEventScanner>(sp => sp.GetRequiredService<DynamoDeveloperMetricsRepository>());
if (builder.Configuration.GetValue("DataLake:Enabled", true))
{
    builder.Services.AddSingleton<IDataLakePublisher, SqsDataLakePublisher>();
    builder.Services.AddSingleton<ReconcileDataLakeUseCase>();
}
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
builder.Services.AddSingleton<IDataLakeReader, S3DataLakeReader>();
builder.Services.AddSingleton<ApiKeyEndpointFilter>();
builder.Services.AddSingleton<QueryDataLakeUseCase>();
builder.Services.AddSingleton<ProcessProcessedEventUseCase>();
builder.Services.AddSingleton<GetDeveloperEventsUseCase>();
builder.Services.AddSingleton<GetDeveloperSummaryUseCase>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<QueueDepthMonitor>();
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing
    .AddAspNetCoreInstrumentation(options => options.Filter = context =>
        context.Request.Path != "/metrics" && context.Request.Path != "/health")
    .AddPipelineSource()
    .AddOtlpExporter());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.UseHttpMetrics();
app.MapMetrics();

var secured = app.MapGroup("").AddEndpointFilter<ApiKeyEndpointFilter>();

secured.MapGet("/metrics/{developerId}", async (
    string developerId,
    GetDeveloperEventsUseCase useCase,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await useCase.ExecuteAsync(developerId, cancellationToken));
});

secured.MapGet("/metrics/{developerId}/summary", async (
    string developerId,
    GetDeveloperSummaryUseCase useCase,
    CancellationToken cancellationToken) =>
{
    var summary = await useCase.ExecuteAsync(developerId, cancellationToken);
    if (summary is null)
        return Results.NotFound(new { message = "Resumo não encontrado." });

    return Results.Ok(summary);
});

secured.MapGet("/lake/events", async (
    DateOnly? from,
    DateOnly? to,
    string? developer_id,
    string? metric_type,
    QueryDataLakeUseCase useCase,
    ILogger<QueryDataLakeUseCase> logger,
    CancellationToken cancellationToken) =>
{
    if (from is null || to is null)
        return Results.BadRequest(new { message = "Informe 'from' e 'to' no formato AAAA-MM-DD." });

    try
    {
        return Results.Ok(await useCase.ExecuteAsync(from.Value, to.Value, developer_id, metric_type, cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { message = exception.Message });
    }
    catch (Exception exception) when (exception is not OperationCanceledException)
    {
        logger.LogError(exception, "Falha ao consultar o data lake.");
        return Results.Json(new { message = "Data lake indisponível." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

secured.MapPost("/lake/reconcile", async (
    DateOnly? from,
    DateOnly? to,
    bool? dry_run,
    ReconcileDataLakeUseCase? useCase,
    ILogger<ReconcileDataLakeUseCase> logger,
    CancellationToken cancellationToken) =>
{
    if (useCase is null)
        return Results.Json(new { message = "Data lake desabilitado." }, statusCode: StatusCodes.Status409Conflict);
    if (from is null || to is null)
        return Results.BadRequest(new { message = "Informe 'from' e 'to' no formato AAAA-MM-DD." });

    try
    {
        return Results.Ok(await useCase.ExecuteAsync(from.Value, to.Value, dry_run ?? false, cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { message = exception.Message });
    }
    catch (Exception exception) when (exception is not OperationCanceledException)
    {
        logger.LogError(exception, "Falha ao reconciliar o data lake.");
        return Results.Json(new { message = "Falha ao reconciliar o data lake." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapGet("/health", async (
    IAmazonSQS sqsClient,
    IAmazonDynamoDB dbClient,
    IConfiguration configuration,
    ILogger<Worker> logger,
    CancellationToken cancellationToken) =>
{
    try
    {
        await sqsClient.GetQueueUrlAsync(new GetQueueUrlRequest
        {
            QueueName = configuration["QueueSettings:ProcessedEventsQueueName"] ?? "processed-events"
        }, cancellationToken);
        await dbClient.DescribeTableAsync(new DescribeTableRequest
        {
            TableName = configuration["DatabaseSettings:EventsTableName"] ?? "events"
        }, cancellationToken);
        await dbClient.DescribeTableAsync(new DescribeTableRequest
        {
            TableName = configuration["DatabaseSettings:DeveloperSummaryTableName"] ?? "developer_summary"
        }, cancellationToken);

        return Results.Ok(new { status = "Healthy" });
    }
    catch (Exception exception)
    {
        logger.LogError(exception, "Health check falhou ao acessar SQS ou DynamoDB.");
        return Results.Json(new { status = "Unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.Run();