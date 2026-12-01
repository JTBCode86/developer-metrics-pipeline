using Processor.Internal.Domain;

namespace Processor.Internal.Application
{
    public class EventProcessorService
    {
        public (bool isValid, string reason) Validate(RawEvent? raw)
        {
            return raw is null
                ? (false, "Evento nulo.")
                : raw.Validate();
        }

        public ProcessedEvent Transform(RawEvent raw, string instanceId)
        {
            return new ProcessedEvent
            {
                EventId = raw.EventId,
                DeveloperId = raw.DeveloperId,
                MetricType = raw.MetricType,
                Value = raw.Value,
                Repository = raw.Repository,
                Timestamp = raw.Timestamp,
                ProcessedAt = DateTime.UtcNow,
                ProcessorId = instanceId
            };
        }
    }
}