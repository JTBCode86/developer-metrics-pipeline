using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public interface IDataLakeReader
    {
        IAsyncEnumerable<ProcessedEvent> ReadAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
    }
}
