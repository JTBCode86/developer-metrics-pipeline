using System.Text.Json.Serialization;
using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Application
{
    public record DataLakeTotal(
        [property: JsonPropertyName("metric_type")] string MetricType,
        [property: JsonPropertyName("count")] int Count,
        [property: JsonPropertyName("sum")] double Sum);

    public record DataLakeQueryResult(
        [property: JsonPropertyName("from")] DateOnly From,
        [property: JsonPropertyName("to")] DateOnly To,
        [property: JsonPropertyName("matched")] int Matched,
        [property: JsonPropertyName("totals")] IReadOnlyList<DataLakeTotal> Totals,
        [property: JsonPropertyName("events")] IReadOnlyList<ProcessedEvent> Events,
        [property: JsonPropertyName("events_truncated")] bool EventsTruncated);

    public class QueryDataLakeUseCase
    {
        public const int MaxRangeDays = 31;
        public const int MaxListedEvents = 200;

        private static readonly HashSet<string> MetricTypes = new(StringComparer.Ordinal)
        {
            "commits", "pull_requests", "review_time_minutes"
        };

        private readonly IDataLakeReader _reader;

        public QueryDataLakeUseCase(IDataLakeReader reader)
        {
            _reader = reader;
        }

        public async Task<DataLakeQueryResult> ExecuteAsync(
            DateOnly from,
            DateOnly to,
            string? developerId,
            string? metricType,
            CancellationToken cancellationToken)
        {
            if (to < from)
                throw new ArgumentException("'to' não pode ser anterior a 'from'.");
            if (to.DayNumber - from.DayNumber + 1 > MaxRangeDays)
                throw new ArgumentException($"O período máximo é de {MaxRangeDays} dias.");
            if (!string.IsNullOrWhiteSpace(metricType) && !MetricTypes.Contains(metricType))
                throw new ArgumentException("metric_type inválido.");

            var matched = new List<ProcessedEvent>();
            await foreach (var ev in _reader.ReadAsync(from, to, cancellationToken))
            {
                if (!string.IsNullOrWhiteSpace(developerId) && ev.DeveloperId != developerId)
                    continue;
                if (!string.IsNullOrWhiteSpace(metricType) && ev.MetricType != metricType)
                    continue;
                matched.Add(ev);
            }

            var totals = matched
                .GroupBy(ev => ev.MetricType)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new DataLakeTotal(group.Key, group.Count(), group.Sum(ev => ev.Value)))
                .ToList();

            var listed = matched
                .OrderByDescending(ev => ev.Timestamp)
                .ThenBy(ev => ev.EventId, StringComparer.Ordinal)
                .Take(MaxListedEvents)
                .ToList();

            return new DataLakeQueryResult(from, to, matched.Count, totals, listed, matched.Count > listed.Count);
        }
    }
}
