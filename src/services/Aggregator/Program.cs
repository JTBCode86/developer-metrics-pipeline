using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Extensions.NETCore.Setup;
using Amazon.SQS;
using Amazon.SQS.Model;
using Aggregator.Internal.Application;
using Aggregator.Internal.Infrastructure.Queue;
using Aggregator.Internal.Infrastructure.Persistence;
using Aggregator.Observability;
using Prometheus;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(45));
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddDefaultAWSOptions(builder.Configuration.GetAWSOptions());
builder.Services.AddAWSService<IAmazonDynamoDB>();
builder.Services.AddAWSService<IAmazonSQS>();
builder.Services.AddSingleton<IDeveloperMetricsRepository, DynamoDeveloperMetricsRepository>();
if (builder.Configuration.GetValue("DataLake:Enabled", true))
    builder.Services.AddSingleton<IDataLakePublisher, SqsDataLakePublisher>();
builder.Services.AddSingleton<ProcessProcessedEventUseCase>();
builder.Services.AddSingleton<GetDeveloperEventsUseCase>();
builder.Services.AddSingleton<GetDeveloperSummaryUseCase>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<QueueDepthMonitor>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.UseHttpMetrics();
app.MapMetrics();

app.MapGet("/metrics/{developerId}", async (
    string developerId,
    GetDeveloperEventsUseCase useCase,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await useCase.ExecuteAsync(developerId, cancellationToken));
});

app.MapGet("/metrics/{developerId}/summary", async (
    string developerId,
    GetDeveloperSummaryUseCase useCase,
    CancellationToken cancellationToken) =>
{
    var summary = await useCase.ExecuteAsync(developerId, cancellationToken);
    if (summary is null)
        return Results.NotFound(new { message = "Resumo não encontrado." });

    return Results.Ok(summary);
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