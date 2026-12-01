using Amazon.SQS;

namespace Aggregator.Observability
{
    // Publica o tamanho das filas e DLQs; falhas aqui nunca afetam o fluxo principal.
    public class QueueDepthMonitor : BackgroundService
    {
        private static readonly string[] Queues =
        {
            "raw-events", "raw-events-dlq",
            "processed-events", "processed-events-dlq",
            "datalake-events", "datalake-events-dlq"
        };

        private readonly IAmazonSQS _sqsClient;
        private readonly ILogger<QueueDepthMonitor> _logger;
        private readonly Dictionary<string, string> _queueUrls = new();

        public QueueDepthMonitor(IAmazonSQS sqsClient, ILogger<QueueDepthMonitor> logger)
        {
            _sqsClient = sqsClient;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                foreach (var queue in Queues)
                {
                    try
                    {
                        if (!_queueUrls.TryGetValue(queue, out var url))
                        {
                            url = (await _sqsClient.GetQueueUrlAsync(queue, stoppingToken)).QueueUrl;
                            _queueUrls[queue] = url;
                        }

                        var attributes = await _sqsClient.GetQueueAttributesAsync(
                            url, new List<string> { "ApproximateNumberOfMessages" }, stoppingToken);
                        AggregatorMetrics.QueueMessages.WithLabels(queue).Set(attributes.ApproximateNumberOfMessages);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        _logger.LogWarning(exception, "Não foi possível ler o tamanho da fila {Queue}.", queue);
                    }
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
