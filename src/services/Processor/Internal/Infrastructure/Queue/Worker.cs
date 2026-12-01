using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Processor.Internal.Application;
using Processor.Internal.Domain;
using Prometheus;
using Pipeline.Tracing;

namespace Processor.Internal.Infrastructure.Queue
{
    public class Worker : BackgroundService
    {
        private static readonly Counter EventsTotal = Metrics.CreateCounter(
            "processor_events_total", "Eventos brutos tratados pelo Processor.", "outcome");
        private static readonly Histogram ProcessingSeconds = Metrics.CreateHistogram(
            "processor_event_processing_seconds", "Duração do processamento de um evento bruto.");

        private readonly IAmazonSQS _sqsClient;
        private readonly ILogger<Worker> _logger;
        private readonly EventProcessorService _processorService;
        private readonly string _rawQueueName;
        private readonly string _processedQueueName;
        private readonly int _maxParallelWorkers;

        private static readonly string InstanceId = "processor-instance-" + Guid.NewGuid().ToString().Substring(0, 8);

        public Worker(
            IAmazonSQS sqsClient,
            IConfiguration configuration,
            ILogger<Worker> logger,
            EventProcessorService processorService)
        {
            _sqsClient = sqsClient ?? throw new ArgumentNullException(nameof(sqsClient));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _processorService = processorService ?? throw new ArgumentNullException(nameof(processorService));

            _rawQueueName = configuration["QueueSettings:RawEventsQueueName"] ?? "raw-events";
            _processedQueueName = configuration["QueueSettings:ProcessedEventsQueueName"] ?? "processed-events";
            _maxParallelWorkers = int.TryParse(configuration["WorkerSettings:Count"], out var count)
                ? Math.Max(1, count)
                : 2;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Processor iniciado. Instance: {InstanceId}", InstanceId);
            var rawQueueUrl = await GetQueueUrlAsync(_rawQueueName, stoppingToken);
            var processedQueueUrl = await GetQueueUrlAsync(_processedQueueName, stoppingToken);
            var messages = Channel.CreateBounded<Message>(new BoundedChannelOptions(_maxParallelWorkers * 10)
            {
                FullMode = BoundedChannelFullMode.Wait
            });
            var workers = Enumerable.Range(0, _maxParallelWorkers)
                .Select(_ => Task.Run(() => ProcessMessagesAsync(messages.Reader, rawQueueUrl, processedQueueUrl)))
                .ToArray();

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        var response = await _sqsClient.ReceiveMessageAsync(new ReceiveMessageRequest
                        {
                            QueueUrl = rawQueueUrl,
                            MaxNumberOfMessages = 10,
                            WaitTimeSeconds = 5,
                            MessageAttributeNames = SqsTracing.AttributeNames,
                            MessageSystemAttributeNames = new List<string> { "ApproximateReceiveCount" }
                        }, stoppingToken);

                        foreach (var message in response.Messages ?? new List<Message>())
                        {
                            await messages.Writer.WriteAsync(message, stoppingToken);
                        }
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Falha ao consultar a fila {QueueName}.", _rawQueueName);
                        await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                    }
                }
            }
            finally
            {
                messages.Writer.TryComplete();
                await Task.WhenAll(workers);
            }
        }

        private async Task<string> GetQueueUrlAsync(string queueName, CancellationToken cancellationToken)
        {
            var response = await _sqsClient.GetQueueUrlAsync(new GetQueueUrlRequest
            {
                QueueName = queueName
            }, cancellationToken);

            return response.QueueUrl;
        }

        private async Task ProcessMessagesAsync(
            ChannelReader<Message> reader,
            string rawQueueUrl,
            string processedQueueUrl)
        {
            await foreach (var message in reader.ReadAllAsync())
            {
                string? eventId = null;
                using var timer = ProcessingSeconds.NewTimer();
                using var activity = SqsTracing.StartConsumer("process raw-event", message);

                try
                {
                    var rawEvent = JsonSerializer.Deserialize<RawEvent>(message.Body);
                    if (rawEvent is null)
                        throw new InvalidDataException("Mensagem bruta vazia ou inválida.");

                    eventId = rawEvent.EventId;
                    activity?.SetTag("event_id", eventId);
                    var (isValid, failureReason) = _processorService.Validate(rawEvent);

                    if (!isValid)
                        throw new InvalidDataException(failureReason);

                    var processedEvent = _processorService.Transform(rawEvent, InstanceId);
                    var publishBody = JsonSerializer.Serialize(processedEvent);

                    await _sqsClient.SendMessageAsync(new SendMessageRequest
                    {
                        QueueUrl = processedQueueUrl,
                        MessageBody = publishBody,
                        MessageAttributes = SqsTracing.CurrentContext()
                    }, CancellationToken.None);
                    await _sqsClient.DeleteMessageAsync(rawQueueUrl, message.ReceiptHandle, CancellationToken.None);
                    EventsTotal.WithLabels("success").Inc();
                    _logger.LogInformation("Evento {EventId} processado.", eventId);
                }
                catch (Exception ex)
                {
                    EventsTotal.WithLabels("failure").Inc();
                    activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.Message);
                    var receiveCount = GetReceiveCount(message);
                    var delaySeconds = Math.Min(5 * Math.Pow(2, receiveCount - 1), 300);
                    _logger.LogWarning(
                        ex,
                        "Falha no evento {EventId} (mensagem {MessageId}, tentativa {ReceiveCount}); será repetido após {DelaySeconds}s.",
                        eventId,
                        message.MessageId,
                        receiveCount,
                        delaySeconds);

                    try
                    {
                        await _sqsClient.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
                        {
                            QueueUrl = rawQueueUrl,
                            ReceiptHandle = message.ReceiptHandle,
                            VisibilityTimeout = (int)delaySeconds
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