using Amazon.SQS;
using Amazon.SQS.Model;
using DataLake.Internal.Application;
using Pipeline.Tracing;
using Prometheus;

namespace DataLake.Internal.Infrastructure.Queue
{
    public class Worker : BackgroundService
    {
        private static readonly Counter EventsTotal = Metrics.CreateCounter(
            "datalake_events_total", "Eventos gravados (ou que falharam) no data lake.", "outcome");

        private readonly IAmazonSQS _sqsClient;
        private readonly WriteEventToDataLakeUseCase _writeEvent;
        private readonly ILogger<Worker> _logger;
        private readonly string _queueName;

        public Worker(
            IAmazonSQS sqsClient,
            WriteEventToDataLakeUseCase writeEvent,
            IConfiguration configuration,
            ILogger<Worker> logger)
        {
            _sqsClient = sqsClient;
            _writeEvent = writeEvent;
            _logger = logger;
            _queueName = configuration["QueueSettings:DataLakeEventsQueueName"] ?? "datalake-events";
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("DataLake Worker iniciado e aguardando mensagens...");
            var queueUrl = (await _sqsClient.GetQueueUrlAsync(new GetQueueUrlRequest
            {
                QueueName = _queueName
            }, stoppingToken)).QueueUrl;

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var response = await _sqsClient.ReceiveMessageAsync(new ReceiveMessageRequest
                    {
                        QueueUrl = queueUrl,
                        MaxNumberOfMessages = 10,
                        WaitTimeSeconds = 20,
                        MessageAttributeNames = SqsTracing.AttributeNames,
                        MessageSystemAttributeNames = new List<string> { "ApproximateReceiveCount" }
                    }, stoppingToken);

                    if (response?.Messages is { Count: > 0 })
                        await ProcessMessagesAsync(response.Messages, queueUrl);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Erro ao consultar a fila {QueueName}.", _queueName);
                    await Task.Delay(5000, stoppingToken);
                }
            }
        }

        private async Task ProcessMessagesAsync(List<Message> messages, string queueUrl)
        {
            foreach (var message in messages)
            {
                using var activity = SqsTracing.StartConsumer("write datalake-event", message);
                try
                {
                    var key = await _writeEvent.ExecuteAsync(message.Body, CancellationToken.None);
                    activity?.SetTag("datalake.key", key);
                    await _sqsClient.DeleteMessageAsync(queueUrl, message.ReceiptHandle, CancellationToken.None);
                    EventsTotal.WithLabels("written").Inc();
                    _logger.LogInformation("Evento gravado no data lake: {Key}.", key);
                }
                catch (Exception ex)
                {
                    EventsTotal.WithLabels("failure").Inc();
                    activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.Message);
                    var receiveCount = GetReceiveCount(message);
                    var delaySeconds = (int)Math.Min(5 * Math.Pow(2, receiveCount - 1), 300);
                    _logger.LogError(
                        ex,
                        "Falha ao gravar mensagem {MessageId} no data lake (tentativa {ReceiveCount}); retry em {DelaySeconds}s.",
                        message.MessageId,
                        receiveCount,
                        delaySeconds);

                    try
                    {
                        await _sqsClient.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
                        {
                            QueueUrl = queueUrl,
                            ReceiptHandle = message.ReceiptHandle,
                            VisibilityTimeout = delaySeconds
                        }, CancellationToken.None);
                    }
                    catch (Exception visibilityException)
                    {
                        _logger.LogError(
                            visibilityException,
                            "Não foi possível reagendar a mensagem {MessageId}; a visibilidade padrão do SQS será usada.",
                            message.MessageId);
                    }
                }
            }
        }

        private static int GetReceiveCount(Message message)
        {
            return message.Attributes is not null
                && message.Attributes.TryGetValue("ApproximateReceiveCount", out var value)
                && int.TryParse(value, out var receiveCount)
                    ? Math.Max(1, receiveCount)
                    : 1;
        }
    }
}
