using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public interface IDataLakePublisher
    {
        Task PublishAsync(ProcessedEvent ev, CancellationToken cancellationToken);
    }
}
