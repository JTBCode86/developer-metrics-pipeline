using Prometheus;

namespace Aggregator.Observability
{
    public static class AggregatorMetrics
    {
        public static readonly Counter Events = Metrics.CreateCounter(
            "aggregator_events_total", "Eventos processados pelo Aggregator.", "outcome");

        public static readonly Counter DataLakePublishFailures = Metrics.CreateCounter(
            "aggregator_datalake_publish_failures_total", "Falhas ao publicar eventos para o data lake.");

        public static readonly Gauge QueueMessages = Metrics.CreateGauge(
            "sqs_queue_messages", "Mensagens visíveis em cada fila SQS (inclui DLQs).", "queue");
    }
}
