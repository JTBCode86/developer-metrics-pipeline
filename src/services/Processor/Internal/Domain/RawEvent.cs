using System.Text.Json.Serialization;

namespace Processor.Internal.Domain
{
    public class RawEvent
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

        public (bool IsValid, string FailureReason) Validate()
        {
            if (!Guid.TryParse(EventId, out _))
                return (false, "event_id obrigatório e deve ser um UUID válido.");

            if (string.IsNullOrWhiteSpace(DeveloperId))
                return (false, "developer_id obrigatório e não pode ser vazio.");

            if (MetricType is not ("commits" or "pull_requests" or "review_time_minutes"))
                return (false, "metric_type inválido.");

            if (!double.IsFinite(Value) || Value < 0)
                return (false, "value deve ser um número finito maior ou igual a zero.");

            if (MetricType == "review_time_minutes" && Value > 1440)
                return (false, "Para 'review_time_minutes', o valor máximo é 1440.");

            if (Timestamp == default)
                return (false, "timestamp obrigatório.");

            if (Timestamp.ToUniversalTime() > DateTime.UtcNow)
                return (false, "timestamp não pode ser uma data futura.");

            return (true, string.Empty);
        }
    }
}