using System;
using System.Text.Json.Serialization;

namespace Aggregator.Internal.Domain
{
    public class ProcessedEvent
    {
        [JsonPropertyName("event_id")]
        public string EventId { get; set; } = string.Empty;

        [JsonPropertyName("developer_id")]
        public string DeveloperId { get; set; } = string.Empty;

        [JsonPropertyName("metric_type")]
        public string MetricType { get; set; } = string.Empty;

        [JsonPropertyName("value")]
        [JsonRequired]
        public double Value { get; set; }

        [JsonPropertyName("repository")]
        public string Repository { get; set; } = string.Empty;

        [JsonPropertyName("timestamp")]
        public DateTime Timestamp { get; set; }

        [JsonPropertyName("processed_at")]
        public DateTime ProcessedAt { get; set; }

        [JsonPropertyName("processor_id")]
        public string ProcessorId { get; set; } = string.Empty;
    }
}