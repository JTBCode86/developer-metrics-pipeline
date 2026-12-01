using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Aggregator.Internal.Infrastructure.Persistence
{
    public class DynamoDeveloperMetricsRepository : IDeveloperMetricsRepository, IEventScanner
    {
        private readonly IAmazonDynamoDB _dynamoDb;
        private readonly string _eventsTableName;
        private readonly string _summaryTableName;

        public DynamoDeveloperMetricsRepository(IAmazonDynamoDB dynamoDb, IConfiguration configuration)
        {
            _dynamoDb = dynamoDb;
            _eventsTableName = configuration["DatabaseSettings:EventsTableName"] ?? "events";
            _summaryTableName = configuration["DatabaseSettings:DeveloperSummaryTableName"] ?? "developer_summary";
        }

        public async Task<bool> PersistIfNewAsync(ProcessedEvent ev, CancellationToken cancellationToken)
        {
            var summaryUpdate = new Update
            {
                TableName = _summaryTableName,
                Key = new Dictionary<string, AttributeValue>
                {
                    ["developer_id"] = new AttributeValue { S = ev.DeveloperId }
                },
                ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                {
                    [":one"] = new AttributeValue { N = "1" },
                    [":amount"] = new AttributeValue { N = ev.Value.ToString("R", CultureInfo.InvariantCulture) }
                }
            };

            if (ev.MetricType == "review_time_minutes")
            {
                summaryUpdate.UpdateExpression = "ADD events_processed :one, review_time_total :amount, review_event_count :one";
            }
            else
            {
                var metricField = AggregatorLogic.GetSummaryAttribute(ev.MetricType);
                summaryUpdate.UpdateExpression = "ADD events_processed :one, #metric :amount";
                summaryUpdate.ExpressionAttributeNames = new Dictionary<string, string>
                {
                    ["#metric"] = metricField
                };
            }

            try
            {
                await _dynamoDb.TransactWriteItemsAsync(new TransactWriteItemsRequest
                {
                    TransactItems = new List<TransactWriteItem>
                    {
                        new()
                        {
                            Put = new Put
                            {
                                TableName = _eventsTableName,
                                Item = ToDynamoItem(ev),
                                ConditionExpression = "attribute_not_exists(event_id)"
                            }
                        },
                        new() { Update = summaryUpdate }
                    }
                }, cancellationToken);
            }
            catch (TransactionCanceledException exception) when (IsDuplicateEvent(exception))
            {
                var existingEvent = await _dynamoDb.GetItemAsync(new GetItemRequest
                {
                    TableName = _eventsTableName,
                    Key = new Dictionary<string, AttributeValue>
                    {
                        ["event_id"] = new AttributeValue { S = ev.EventId }
                    },
                    ConsistentRead = true
                }, cancellationToken);

                if (!existingEvent.IsItemSet)
                    throw new InvalidOperationException($"Evento duplicado {ev.EventId} não encontrado na tabela de eventos.", exception);

                await UpdateLastActivityAsync(
                    existingEvent.Item["developer_id"].S,
                    DateTime.Parse(existingEvent.Item["timestamp"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    cancellationToken);
                return true;
            }

            await UpdateLastActivityAsync(ev.DeveloperId, ev.Timestamp, cancellationToken);
            return false;
        }

        public async Task<IReadOnlyList<ProcessedEvent>> GetDeveloperEventsAsync(
            string developerId,
            CancellationToken cancellationToken)
        {
            var events = new List<ProcessedEvent>();
            Dictionary<string, AttributeValue>? lastEvaluatedKey = null;

            do
            {
                var response = await _dynamoDb.ScanAsync(new ScanRequest
                {
                    TableName = _eventsTableName,
                    FilterExpression = "developer_id = :developerId",
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                    {
                        [":developerId"] = new AttributeValue { S = developerId }
                    },
                    ExclusiveStartKey = lastEvaluatedKey
                }, cancellationToken);

                events.AddRange(response.Items.Select(MapEvent));
                lastEvaluatedKey = response.LastEvaluatedKey;
            } while (lastEvaluatedKey is { Count: > 0 });

            return events;
        }

        public async IAsyncEnumerable<ProcessedEvent> ScanAsync(
            DateOnly from,
            DateOnly to,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            // Os timestamps são gravados em ISO 8601 UTC, então a comparação de strings respeita a ordem cronológica.
            Dictionary<string, AttributeValue>? lastEvaluatedKey = null;
            do
            {
                var response = await _dynamoDb.ScanAsync(new ScanRequest
                {
                    TableName = _eventsTableName,
                    FilterExpression = "#ts >= :start AND #ts < :end",
                    ExpressionAttributeNames = new Dictionary<string, string> { ["#ts"] = "timestamp" },
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                    {
                        [":start"] = new AttributeValue { S = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
                        [":end"] = new AttributeValue { S = to.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
                    },
                    ExclusiveStartKey = lastEvaluatedKey
                }, cancellationToken);

                foreach (var item in response.Items)
                    yield return MapEvent(item);

                lastEvaluatedKey = response.LastEvaluatedKey;
            } while (lastEvaluatedKey is { Count: > 0 });
        }

        public async Task<DeveloperSummary?> GetDeveloperSummaryAsync(
            string developerId,
            CancellationToken cancellationToken)
        {
            var response = await _dynamoDb.GetItemAsync(new GetItemRequest
            {
                TableName = _summaryTableName,
                Key = new Dictionary<string, AttributeValue>
                {
                    ["developer_id"] = new AttributeValue { S = developerId }
                },
                ConsistentRead = true
            }, cancellationToken);

            if (!response.IsItemSet)
                return null;

            var item = response.Item;
            var summary = new DeveloperSummary
            {
                DeveloperId = developerId,
                TotalCommits = GetNumber(item, "total_commits"),
                TotalPullRequests = GetNumber(item, "total_pull_requests"),
                ReviewTimeTotal = GetNumber(item, "review_time_total"),
                ReviewEventCount = GetInteger(item, "review_event_count"),
                EventsProcessed = GetInteger(item, "events_processed"),
                LastActivity = item.TryGetValue("last_activity", out var activity)
                    ? DateTime.Parse(activity.S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                    : default
            };

            summary.AvgReviewTimeMinutes = summary.ReviewEventCount == 0
                ? 0
                : Math.Round(summary.ReviewTimeTotal / summary.ReviewEventCount, 2);

            return summary;
        }

        private async Task UpdateLastActivityAsync(string developerId, DateTime timestamp, CancellationToken cancellationToken)
        {
            try
            {
                await _dynamoDb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = _summaryTableName,
                    Key = new Dictionary<string, AttributeValue>
                    {
                        ["developer_id"] = new AttributeValue { S = developerId }
                    },
                    UpdateExpression = "SET last_activity = :activity",
                    ConditionExpression = "attribute_not_exists(last_activity) OR last_activity < :activity",
                    ExpressionAttributeValues = new Dictionary<string, AttributeValue>
                    {
                        [":activity"] = new AttributeValue
                        {
                            S = timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                        }
                    }
                }, cancellationToken);
            }
            catch (ConditionalCheckFailedException)
            {
            }
        }

        private static Dictionary<string, AttributeValue> ToDynamoItem(ProcessedEvent ev)
        {
            return new Dictionary<string, AttributeValue>
            {
                ["event_id"] = new AttributeValue { S = ev.EventId },
                ["developer_id"] = new AttributeValue { S = ev.DeveloperId },
                ["metric_type"] = new AttributeValue { S = ev.MetricType },
                ["value"] = new AttributeValue { N = ev.Value.ToString("R", CultureInfo.InvariantCulture) },
                ["repository"] = new AttributeValue { S = ev.Repository },
                ["timestamp"] = new AttributeValue { S = ev.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) },
                ["processed_at"] = new AttributeValue { S = ev.ProcessedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) },
                ["processor_id"] = new AttributeValue { S = ev.ProcessorId }
            };
        }

        private static ProcessedEvent MapEvent(Dictionary<string, AttributeValue> item)
        {
            return new ProcessedEvent
            {
                EventId = item["event_id"].S,
                DeveloperId = item["developer_id"].S,
                MetricType = item["metric_type"].S,
                Value = GetNumber(item, "value"),
                Repository = item["repository"].S,
                Timestamp = DateTime.Parse(item["timestamp"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                ProcessedAt = DateTime.Parse(item["processed_at"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                ProcessorId = item["processor_id"].S
            };
        }

        private static int GetInteger(Dictionary<string, AttributeValue> item, string key)
        {
            return item.TryGetValue(key, out var value)
                ? int.Parse(value.N, CultureInfo.InvariantCulture)
                : 0;
        }

        private static double GetNumber(Dictionary<string, AttributeValue> item, string key)
        {
            return item.TryGetValue(key, out var value)
                ? double.Parse(value.N, CultureInfo.InvariantCulture)
                : 0;
        }

        private static bool IsDuplicateEvent(TransactionCanceledException exception)
        {
            return exception.CancellationReasons is { Count: > 0 }
                && exception.CancellationReasons[0].Code == "ConditionalCheckFailed";
        }
    }
}
