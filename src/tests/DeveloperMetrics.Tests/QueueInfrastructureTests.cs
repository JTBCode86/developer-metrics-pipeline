using System.Diagnostics;
using System.Text.Json;
using Aggregator.Internal.Domain;
using Aggregator.Internal.Infrastructure.Queue;
using Aggregator.Observability;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace DeveloperMetrics.Tests;

public class QueueInfrastructureTests
{
    [Fact]
    public async Task Publisher_ReusesQueueUrl_AndPropagatesTraceContext()
    {
        var sqs = Substitute.For<IAmazonSQS>();
        sqs.GetQueueUrlAsync(Arg.Any<GetQueueUrlRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GetQueueUrlResponse { QueueUrl = "queue-url" });
        sqs.SendMessageAsync(Arg.Any<SendMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageResponse());
        var publisher = new SqsDataLakePublisher(sqs, new ConfigurationBuilder().Build());
        using var parent = new Activity("parent").SetIdFormat(ActivityIdFormat.W3C).Start();
        var ev = new ProcessedEvent { EventId = "event", DeveloperId = "dev" };

        await publisher.PublishAsync(ev, CancellationToken.None);
        await publisher.PublishAsync(ev, CancellationToken.None);

        await sqs.Received(1).GetQueueUrlAsync(
            Arg.Is<GetQueueUrlRequest>(r => r.QueueName == "datalake-events"), Arg.Any<CancellationToken>());
        await sqs.Received(2).SendMessageAsync(Arg.Is<SendMessageRequest>(r =>
            r.QueueUrl == "queue-url"
            && r.MessageAttributes["traceparent"].StringValue == parent.Id
            && JsonSerializer.Deserialize<ProcessedEvent>(r.MessageBody, (JsonSerializerOptions?)null)!.EventId == "event"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task QueueMonitor_ContinuesAfterQueueFailure_AndStopsDuringDelay()
    {
        var sqs = Substitute.For<IAmazonSQS>();
        var lastQueueRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sqs.GetQueueUrlAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => new GetQueueUrlResponse { QueueUrl = call.ArgAt<string>(0) });
        sqs.GetQueueAttributesAsync(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var name = call.ArgAt<string>(0);
                if (name == "raw-events")
                    throw new AmazonSQSException("unavailable");
                if (name == "datalake-events-dlq")
                    lastQueueRead.TrySetResult();
                return new GetQueueAttributesResponse
                {
                    Attributes = new Dictionary<string, string> { ["ApproximateNumberOfMessages"] = "2" }
                };
            });
        using var monitor = new QueueDepthMonitor(sqs, NullLogger<QueueDepthMonitor>.Instance);

        await monitor.StartAsync(CancellationToken.None);
        try
        {
            await lastQueueRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await monitor.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        await sqs.Received(6).GetQueueUrlAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await sqs.Received(1).GetQueueAttributesAsync("datalake-events-dlq", Arg.Any<List<string>>(), Arg.Any<CancellationToken>());
    }
}
