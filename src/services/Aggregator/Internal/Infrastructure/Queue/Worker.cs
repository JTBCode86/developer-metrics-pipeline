using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;
using Aggregator.Observability;
using Amazon.SQS;
using Amazon.SQS.Model;
using Pipeline.Tracing;
using System.Text.Json;

namespace Aggregator.Internal.Infrastructure.Queue
{
    public class Worker : BackgroundService
    {
        private readonly IAmazonSQS _sqsClient;
        private readonly ProcessProcessedEventUseCase _processProcessedEvent;
        private readonly ILogger<Worker> _logger;
        private readonly string _queueName;

        public Worker(
            IAmazonSQS sqsClient,
            ProcessProcessedEventUseCase processProcessedEvent,
            IConfiguration configuration,
            ILogger<Worker> logger)
        {
            _sqsClient = sqsClient;
            _processProcessedEvent = processProcessedEvent;
            _logger = logger;
            _queueName = configuration["QueueSettings:ProcessedEventsQueueName"] ?? "processed-events";
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Aggregator Worker iniciado e aguardando mensagens...");
            var queueUrlResponse = await _sqsClient.GetQueueUrlAsync(new GetQueueUrlRequest
            {
                QueueName = _queueName
            }, stoppingToken);
            var queueUrl = queueUrlResponse.QueueUrl;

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

                    if (response?.Messages != null && response.Messages.Count > 0)
                    {
                        await ProcessMessagesAsync(response.Messages, queueUrl);
                    }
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
                string? eventId = null;
                using var activity = SqsTracing.StartConsumer("aggregate processed-event", message);

                try
                {
                    var ev = JsonSerializer.Deserialize<ProcessedEvent>(message.Body);
                    if (ev is null)
                        throw new InvalidDataException("Mensagem processada vazia ou inválida.");

                    eventId = ev.EventId;
                    activity?.SetTag("event_id", eventId);

                    var wasAlreadyProcessed = await _processProcessedEvent.ExecuteAsync(ev, CancellationToken.None);
                    await _sqsClient.DeleteMessageAsync(queueUrl, message.ReceiptHandle, CancellationToken.None);
                    AggregatorMetrics.Events.WithLabels(wasAlreadyProcessed ? "duplicate" : "persisted").Inc();

                    if (wasAlreadyProcessed)
                        _logger.LogInformation("Evento duplicado {EventId} ignorado com segurança.", ev.EventId);
                    else
                        _logger.LogInformation("Evento {EventId} persistido.", ev.EventId);
                }
                catch (Exception ex)
                {
                    AggregatorMetrics.Events.WithLabels("failure").Inc();
                    activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.Message);
                    var receiveCount = GetReceiveCount(message);
                    var delaySeconds = (int)Math.Min(5 * Math.Pow(2, receiveCount - 1), 300);
                    _logger.LogError(
                        ex,
                        "Falha no evento {EventId} (mensagem {MessageId}, tentativa {ReceiveCount}); retry em {DelaySeconds}s.",
                        eventId,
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