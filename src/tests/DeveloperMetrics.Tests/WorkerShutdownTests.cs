using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Processor.Internal.Application;
using System.Text.Json;
using AggregatorWorker = Aggregator.Internal.Infrastructure.Queue.Worker;
using ProcessorWorker = Processor.Internal.Infrastructure.Queue.Worker;

namespace DeveloperMetrics.Tests;

public class WorkerShutdownTests
{
    [Fact]
    public async Task Processor_Drains_An_Accepted_Message_On_Shutdown()
    {
        var message = JsonSerializer.Serialize(new Processor.Internal.Domain.RawEvent
        {
            EventId = Guid.NewGuid().ToString(),
            DeveloperId = "developer",
            MetricType = "commits",
            Value = 1,
            Timestamp = DateTime.UtcNow
        });
        using var sqs = new ControlledSqs(message, blockSend: true);
        using var worker = new ProcessorWorker(
            sqs, Configuration(), NullLogger<ProcessorWorker>.Instance, new EventProcessorService());

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await sqs.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var stop = worker.StopAsync(CancellationToken.None);
            Assert.False(stop.IsCompleted);

            sqs.AllowSend.TrySetResult();
            await stop.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, sqs.DeletedCount);
        }
        finally
        {
            sqs.AllowSend.TrySetResult();
        }
    }

    [Fact]
    public async Task Aggregator_Drains_An_Accepted_Message_On_Shutdown()
    {
        var message = JsonSerializer.Serialize(new ProcessedEvent
        {
            EventId = Guid.NewGuid().ToString(),
            DeveloperId = "developer",
            MetricType = "commits",
            Value = 1,
            Timestamp = DateTime.UtcNow
        });
        using var sqs = new ControlledSqs(message, blockSend: false);
        var repository = new ControlledRepository();
        using var worker = new AggregatorWorker(
            sqs, new ProcessProcessedEventUseCase(repository), Configuration(), NullLogger<AggregatorWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await repository.PersistStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var stop = worker.StopAsync(CancellationToken.None);
            Assert.False(stop.IsCompleted);

            repository.AllowPersist.TrySetResult();
            await stop.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, sqs.DeletedCount);
        }
        finally
        {
            repository.AllowPersist.TrySetResult();
        }
    }

    private static IConfiguration Configuration() => new ConfigurationBuilder().Build();

    private sealed class ControlledSqs : AmazonSQSClient
    {
        private readonly string _body;
        private readonly bool _blockSend;
        private int _received;
        private int _deleted;

        public ControlledSqs(string body, bool blockSend)
            : base(new AnonymousAWSCredentials(), new AmazonSQSConfig { ServiceURL = "http://localhost:4566" })
        {
            _body = body;
            _blockSend = blockSend;
        }

        public TaskCompletionSource SendStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowSend { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int DeletedCount => Volatile.Read(ref _deleted);

        public override Task<GetQueueUrlResponse> GetQueueUrlAsync(GetQueueUrlRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new GetQueueUrlResponse { QueueUrl = "http://localhost/" + request.QueueName });

        public override async Task<ReceiveMessageResponse> ReceiveMessageAsync(ReceiveMessageRequest request, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _received, 1) == 0)
                return new ReceiveMessageResponse { Messages = new List<Message> { new() { Body = _body, ReceiptHandle = "receipt" } } };

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Receive should have been cancelled.");
        }

        public override async Task<SendMessageResponse> SendMessageAsync(string queueUrl, string messageBody, CancellationToken cancellationToken = default)
        {
            SendStarted.TrySetResult();
            if (_blockSend)
                await AllowSend.Task;
            return new SendMessageResponse();
        }

        public override Task<DeleteMessageResponse> DeleteMessageAsync(string queueUrl, string receiptHandle, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _deleted);
            return Task.FromResult(new DeleteMessageResponse());
        }
    }

    private sealed class ControlledRepository : IDeveloperMetricsRepository
    {
        public TaskCompletionSource PersistStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowPersist { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<bool> PersistIfNewAsync(ProcessedEvent ev, CancellationToken cancellationToken)
        {
            PersistStarted.TrySetResult();
            await AllowPersist.Task;
            return false;
        }

        public Task<IReadOnlyList<ProcessedEvent>> GetDeveloperEventsAsync(string developerId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ProcessedEvent>>(Array.Empty<ProcessedEvent>());

        public Task<DeveloperSummary?> GetDeveloperSummaryAsync(string developerId, CancellationToken cancellationToken)
            => Task.FromResult<DeveloperSummary?>(null);
    }
}
