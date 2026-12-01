namespace Aggregator.Internal.Domain
{
    public static class AggregatorLogic
    {
        public static string GetSummaryAttribute(string metricType)
        {
            return metricType switch
            {
                "commits" => "total_commits",
                "pull_requests" => "total_pull_requests",
                "review_time_minutes" => "review_time_total",
                _ => throw new ArgumentOutOfRangeException(nameof(metricType), metricType, "Tipo de métrica inválido.")
            };
        }
    }
}