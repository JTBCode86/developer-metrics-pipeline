using System;
using System.Text.Json.Serialization;

namespace Aggregator.Internal.Domain
{
    public class DeveloperSummary
    {
        [JsonPropertyName("developer_id")]
        public string DeveloperId { get; set; } = string.Empty;

        [JsonPropertyName("total_commits")]
        public double TotalCommits { get; set; }

        [JsonPropertyName("total_pull_requests")]
        public double TotalPullRequests { get; set; }

        [JsonPropertyName("avg_review_time_minutes")]
        public double AvgReviewTimeMinutes { get; set; }

        [JsonPropertyName("review_time_total")]
        public double ReviewTimeTotal { get; set; }

        [JsonPropertyName("review_event_count")]
        public int ReviewEventCount { get; set; }

        [JsonPropertyName("events_processed")]
        public int EventsProcessed { get; set; }

        [JsonPropertyName("last_activity")]
        public DateTime LastActivity { get; set; }

        public void UpdateMetrics(string metricType, double value, DateTime activityDate)
        {
            EventsProcessed++;

            if (activityDate > LastActivity)
                LastActivity = activityDate;

            switch (metricType.ToLower())
            {
                case "commits":
                    TotalCommits += value;
                    break;
                case "pull_requests":
                    TotalPullRequests += value;
                    break;
                case "review_time_minutes":
                    ReviewTimeTotal += value;
                    ReviewEventCount++;
                    AvgReviewTimeMinutes = Math.Round(ReviewTimeTotal / ReviewEventCount, 2);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(metricType), metricType, "Tipo de métrica inválido.");
            }
        }
    }
}