using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public class GetDeveloperEventsUseCase
    {
        private readonly IDeveloperMetricsRepository _repository;

        public GetDeveloperEventsUseCase(IDeveloperMetricsRepository repository)
        {
            _repository = repository;
        }

        public Task<IReadOnlyList<ProcessedEvent>> ExecuteAsync(
            string developerId,
            CancellationToken cancellationToken)
        {
            return _repository.GetDeveloperEventsAsync(developerId, cancellationToken);
        }
    }
}
