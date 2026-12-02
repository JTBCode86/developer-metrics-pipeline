using System.Diagnostics;
using System.Text.Json;
using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using DataLake.Internal.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Processor.Internal.Application;
using AggregatorWorker = Aggregator.Internal.Infrastructure.Queue.Worker;
using DataLakeWorker = DataLake.Internal.Infrastructure.Queue.Worker;
using ProcessorWorker = Processor.Internal.Infrastructure.Queue.Worker;

namespace DeveloperMetrics.Tests;

public class WorkerProcessingTests
{
    [Theory]
    [InlineData("processor")]
    [InlineData("aggregator")]
    [InlineData("datalake")]
    public async Task Worker_LogsQueueFailure_AndStopsDuringRetryDelay(string kind)
    {
        using var sqs = new FailingReceiveSqs();
        var config = new ConfigurationBuilder().Build();
        var processorLogger = new ErrorLogger<ProcessorWorker>();
        var aggregatorLogger = new ErrorLogger<AggregatorWorker>();
        var dataLakeLogger = new ErrorLogger<DataLakeWorker>();
        var repository = Substitute.For<IDeveloperMetricsRepository>();
        var storage = Substitute.For<IDataLakeStorage>();
        using BackgroundService worker = kind switch
        {
            "processor" => new ProcessorWorker(sqs, config, processorLogger, new EventProcessorService()),
            "aggregator" => new AggregatorWorker(sqs, new ProcessProcessedEventUseCase(repository), config, aggregatorLogger),
            "datalake" => new DataLakeWorker(sqs, new WriteEventToDataLakeUseCase(storage), config, dataLakeLogger),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var logged = kind switch
        {
            "processor" => processorLogger.ErrorLogged.Task,
            "aggregator" => aggregatorLogger.ErrorLogged.Task,
            _ => dataLakeLogger.ErrorLogged.Task
        };

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await logged.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.True(logged.IsCompletedSuccessfully);
    }

    [Theory]
    [InlineData("processor", true, false)]
    [InlineData("processor", false, false)]
    [InlineData("processor", false, true)]
    [InlineData("aggregator", true, false)]
    [InlineData("aggregator", false, false)]
    [InlineData("aggregator", false, true)]
    [InlineData("datalake", true, false)]
    [InlineData("datalake", false, false)]
    [InlineData("datalake", false, true)]
    public async Task Worker_DeletesSuccessfulMessages_AndReschedulesFailures(
        string kind, bool valid, bool visibilityFails)
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "DeveloperMetrics.Pipeline",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);
        using var parent = new Activity("parent").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid().ToString();
        var body = valid
            ? JsonSerializer.Serialize(new ProcessedEvent
            {
                EventId = id, DeveloperId = "dev", MetricType = "commits", Value = 1,
                Timestamp = DateTime.UtcNow, ProcessedAt = DateTime.UtcNow
            })
            : "not-json";
        var message = new Message
        {
            Body = body, ReceiptHandle = "receipt", MessageId = "message",
            Attributes = new Dictionary<string, string> { ["ApproximateReceiveCount"] = "3" },
            MessageAttributes = new Dictionary<string, MessageAttributeValue>
            {
                ["traceparent"] = new() { DataType = "String", StringValue = parent.Id }
            }
        };
        using var sqs = new OneMessageSqs(message, visibilityFails);
        var repository = Substitute.For<IDeveloperMetricsRepository>();
        repository.PersistIfNewAsync(Arg.Any<ProcessedEvent>(), Arg.Any<CancellationToken>()).Returns(false);
        var storage = Substitute.For<IDataLakeStorage>();
        var config = new ConfigurationBuilder().Build();
        using BackgroundService worker = kind switch
        {
            "processor" => new ProcessorWorker(sqs, config, NullLogger<ProcessorWorker>.Instance, new EventProcessorService()),
            "aggregator" => new AggregatorWorker(sqs, new ProcessProcessedEventUseCase(repository), config, NullLogger<AggregatorWorker>.Instance),
            "datalake" => new DataLakeWorker(sqs, new WriteEventToDataLakeUseCase(storage), config, NullLogger<DataLakeWorker>.Instance),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await sqs.Handled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        if (valid)
        {
            Assert.Equal(1, sqs.DeletedCount);
            Assert.Null(sqs.VisibilityRequest);
            if (kind == "processor")
                Assert.NotNull(sqs.SentMessage);
            if (kind == "datalake")
                await storage.Received(1).WriteAsync(
                    Arg.Is<string>(key => key.EndsWith($"/{id}.jsonl")), Arg.Any<string>(), CancellationToken.None);
        }
        else
        {
            Assert.Equal(0, sqs.DeletedCount);
            Assert.NotNull(sqs.VisibilityRequest);
            Assert.Equal(20, sqs.VisibilityRequest.VisibilityTimeout);
            Assert.Equal("receipt", sqs.VisibilityRequest.ReceiptHandle);
        }
    }

    private sealed class OneMessageSqs : AmazonSQSClient
    {
        private readonly Message _message;
        private readonly bool _visibilityFails;
        private int _received;

        public OneMessageSqs(Message message, bool visibilityFails)
            : base(new AnonymousAWSCredentials(), new AmazonSQSConfig { ServiceURL = "http://localhost:4566" })
        {
            _message = message;
            _visibilityFails = visibilityFails;
        }

        public TaskCompletionSource Handled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int DeletedCount { get; private set; }
        public SendMessageRequest? SentMessage { get; private set; }
        public ChangeMessageVisibilityRequest? VisibilityRequest { get; private set; }

        public override Task<GetQueueUrlResponse> GetQueueUrlAsync(GetQueueUrlRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new GetQueueUrlResponse { QueueUrl = "http://localhost/" + request.QueueName });

        public override async Task<ReceiveMessageResponse> ReceiveMessageAsync(ReceiveMessageRequest request, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _received, 1) == 0)
                return new ReceiveMessageResponse { Messages = [_message] };
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Receive should have been cancelled.");
        }

        public override Task<SendMessageResponse> SendMessageAsync(SendMessageRequest request, CancellationToken cancellationToken = default)
        {
            SentMessage = request;
            return Task.FromResult(new SendMessageResponse());
        }

        public override Task<DeleteMessageResponse> DeleteMessageAsync(string queueUrl, string receiptHandle, CancellationToken cancellationToken = default)
        {
            DeletedCount++;
            Handled.TrySetResult();
            return Task.FromResult(new DeleteMessageResponse());
        }

        public override Task<ChangeMessageVisibilityResponse> ChangeMessageVisibilityAsync(ChangeMessageVisibilityRequest request, CancellationToken cancellationToken = default)
        {
            VisibilityRequest = request;
            Handled.TrySetResult();
            if (_visibilityFails)
                throw new AmazonSQSException("SQS unavailable");
            return Task.FromResult(new ChangeMessageVisibilityResponse());
        }
    }

    private sealed class FailingReceiveSqs : AmazonSQSClient
    {
        public FailingReceiveSqs()
            : base(new AnonymousAWSCredentials(), new AmazonSQSConfig { ServiceURL = "http://localhost:4566" })
        {
        }

        public override Task<GetQueueUrlResponse> GetQueueUrlAsync(GetQueueUrlRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new GetQueueUrlResponse { QueueUrl = "http://localhost/" + request.QueueName });

        public override Task<ReceiveMessageResponse> ReceiveMessageAsync(ReceiveMessageRequest request, CancellationToken cancellationToken = default)
            => throw new AmazonSQSException("SQS unavailable");
    }

    private sealed class ErrorLogger<T> : ILogger<T>
    {
        public TaskCompletionSource ErrorLogged { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error && exception is AmazonSQSException)
                ErrorLogged.TrySetResult();
        }
    }
}
