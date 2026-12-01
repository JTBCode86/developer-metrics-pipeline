using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public class GetDeveloperSummaryUseCase
    {
        private readonly IDeveloperMetricsRepository _repository;

        public GetDeveloperSummaryUseCase(IDeveloperMetricsRepository repository)
        {
            _repository = repository;
        }

        public Task<DeveloperSummary?> ExecuteAsync(string developerId, CancellationToken cancellationToken)
        {
            return _repository.GetDeveloperSummaryAsync(developerId, cancellationToken);
        }
    }
}
