using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public class ProcessProcessedEventUseCase
    {
        private readonly IDeveloperMetricsRepository _repository;

        public ProcessProcessedEventUseCase(IDeveloperMetricsRepository repository)
        {
            _repository = repository;
        }

        public Task<bool> ExecuteAsync(ProcessedEvent ev, CancellationToken cancellationToken)
        {
            Validate(ev);
            return _repository.PersistIfNewAsync(ev, cancellationToken);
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
