using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public interface IDeveloperMetricsRepository
    {
        Task<bool> PersistIfNewAsync(ProcessedEvent ev, CancellationToken cancellationToken);

        Task<IReadOnlyList<ProcessedEvent>> GetDeveloperEventsAsync(
            string developerId,
            CancellationToken cancellationToken);

        Task<DeveloperSummary?> GetDeveloperSummaryAsync(
            string developerId,
            CancellationToken cancellationToken);
    }
}
