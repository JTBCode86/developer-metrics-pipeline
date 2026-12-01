using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public interface IEventScanner
    {
        // Eventos persistidos cujo timestamp (UTC) cai entre 'from' e 'to', inclusive.
        IAsyncEnumerable<ProcessedEvent> ScanAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
    }
}
