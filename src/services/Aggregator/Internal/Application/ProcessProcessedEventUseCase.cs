using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public class ProcessProcessedEventUseCase
    {
        private readonly IDeveloperMetricsRepository _repository;

        private readonly IDataLakePublisher? _dataLakePublisher;
        private readonly ILogger<ProcessProcessedEventUseCase>? _logger;

        public ProcessProcessedEventUseCase(
            IDeveloperMetricsRepository repository,
            IDataLakePublisher? dataLakePublisher = null,
            ILogger<ProcessProcessedEventUseCase>? logger = null)
        {
            _repository = repository;
            _dataLakePublisher = dataLakePublisher;
            _logger = logger;
        }

        public async Task<bool> ExecuteAsync(ProcessedEvent ev, CancellationToken cancellationToken)
        {
            Validate(ev);
            var wasAlreadyProcessed = await _repository.PersistIfNewAsync(ev, cancellationToken);
            if (!wasAlreadyProcessed)
                await PublishToDataLakeAsync(ev);

            return wasAlreadyProcessed;
        }

        // O data lake é secundário: uma falha aqui não pode afetar o fluxo principal.
        private async Task PublishToDataLakeAsync(ProcessedEvent ev)
        {
            if (_dataLakePublisher is null)
                return;

            try
            {
                await _dataLakePublisher.PublishAsync(ev, CancellationToken.None);
            }
            catch (Exception exception)
            {
                Observability.AggregatorMetrics.DataLakePublishFailures.Inc();
                _logger?.LogWarning(exception, "Evento {EventId} não foi enviado ao data lake.", ev.EventId);
            }
        }

        private static void Validate(ProcessedEvent ev)
        {
            if (ev is null)
                throw new InvalidDataException("Mensagem processada vazia ou inválida.");
            if (!Guid.TryParse(ev.EventId, out _))
                throw new InvalidDataException("event_id inválido.");
            if (string.IsNullOrWhiteSpace(ev.DeveloperId))
                throw new InvalidDataException("developer_id obrigatório.");
            if (ev.Timestamp == default || !double.IsFinite(ev.Value) || ev.Value < 0)
                throw new InvalidDataException("Timestamp ou value inválido.");

            try
            {
                _ = AggregatorLogic.GetSummaryAttribute(ev.MetricType);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new InvalidDataException("metric_type inválido.", exception);
            }

            if (ev.MetricType == "review_time_minutes" && ev.Value > 1440)
                throw new InvalidDataException("review_time_minutes não pode exceder 1440.");
        }
    }
}
