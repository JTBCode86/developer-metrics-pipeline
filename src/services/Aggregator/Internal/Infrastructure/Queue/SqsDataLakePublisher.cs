using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;
using Amazon.SQS;
using Amazon.SQS.Model;
using Pipeline.Tracing;
using System.Text.Json;

namespace Aggregator.Internal.Infrastructure.Queue
{
    public class SqsDataLakePublisher : IDataLakePublisher
    {
        private readonly IAmazonSQS _sqsClient;
        private readonly string _queueName;
        private string? _queueUrl;

        public SqsDataLakePublisher(IAmazonSQS sqsClient, IConfiguration configuration)
        {
            _sqsClient = sqsClient;
            _queueName = configuration["QueueSettings:DataLakeEventsQueueName"] ?? "datalake-events";
        }

        public async Task PublishAsync(ProcessedEvent ev, CancellationToken cancellationToken)
        {
            _queueUrl ??= (await _sqsClient.GetQueueUrlAsync(new GetQueueUrlRequest
            {
                QueueName = _queueName
            }, cancellationToken)).QueueUrl;

            await _sqsClient.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = _queueUrl,
                MessageBody = JsonSerializer.Serialize(ev),
                MessageAttributes = SqsTracing.CurrentContext()
            }, cancellationToken);
        }
    }
}
