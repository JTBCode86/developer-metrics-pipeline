using Aggregator.Internal.Domain;
using Aggregator.Internal.Infrastructure.Persistence;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Configuration;
using NSubstitute;

namespace DeveloperMetrics.Tests;

public class DynamoRepositoryQueriesTests
{
    private static DynamoDeveloperMetricsRepository Create(IAmazonDynamoDB db) =>
        new(db, new ConfigurationBuilder().Build());

    private static Dictionary<string, AttributeValue> Event(string id) => new()
    {
        ["event_id"] = new() { S = id },
        ["developer_id"] = new() { S = "dev" },
        ["metric_type"] = new() { S = "commits" },
        ["value"] = new() { N = "2.5" },
        ["repository"] = new() { S = "repo" },
        ["timestamp"] = new() { S = "2025-01-01T10:00:00Z" },
        ["processed_at"] = new() { S = "2025-01-01T10:01:00Z" },
        ["processor_id"] = new() { S = "processor" }
    };

    [Fact]
    public async Task DeveloperEvents_FollowsPagination_AndMapsEvents()
    {
        var db = Substitute.For<IAmazonDynamoDB>();
        var cursor = new Dictionary<string, AttributeValue> { ["event_id"] = new() { S = "next" } };
        db.ScanAsync(Arg.Any<ScanRequest>(), Arg.Any<CancellationToken>()).Returns(
            new ScanResponse { Items = [Event("first")], LastEvaluatedKey = cursor },
            new ScanResponse { Items = [Event("second")], LastEvaluatedKey = [] });

        var events = await Create(db).GetDeveloperEventsAsync("dev", CancellationToken.None);

        Assert.Equal(["first", "second"], events.Select(e => e.EventId));
        Assert.Equal(2.5, events[0].Value);
        Assert.Equal("repo", events[0].Repository);
        await db.Received(1).ScanAsync(Arg.Is<ScanRequest>(r =>
            r.TableName == "events" && r.ExpressionAttributeValues[":developerId"].S == "dev"
            && r.ExclusiveStartKey == cursor), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Scan_FollowsPagination_AndUsesInclusiveDateRange()
    {
        var db = Substitute.For<IAmazonDynamoDB>();
        var cursor = new Dictionary<string, AttributeValue> { ["event_id"] = new() { S = "next" } };
        db.ScanAsync(Arg.Any<ScanRequest>(), Arg.Any<CancellationToken>()).Returns(
            new ScanResponse { Items = [Event("first")], LastEvaluatedKey = cursor },
            new ScanResponse { Items = [Event("second")], LastEvaluatedKey = [] });
        var events = new List<ProcessedEvent>();

        await foreach (var ev in Create(db).ScanAsync(new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 2), CancellationToken.None))
            events.Add(ev);

        Assert.Equal(["first", "second"], events.Select(e => e.EventId));
        await db.Received(1).ScanAsync(Arg.Is<ScanRequest>(r =>
            r.ExpressionAttributeValues[":start"].S == "2025-01-01"
            && r.ExpressionAttributeValues[":end"].S == "2025-01-03"
            && r.ExclusiveStartKey == cursor), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Summary_MapsNumbersAndCalculatesReviewAverage()
    {
        var db = Substitute.For<IAmazonDynamoDB>();
        db.GetItemAsync(Arg.Any<GetItemRequest>(), Arg.Any<CancellationToken>()).Returns(
            new GetItemResponse { Item = new()
            {
                ["total_commits"] = new() { N = "3.5" },
                ["total_pull_requests"] = new() { N = "2" },
                ["review_time_total"] = new() { N = "10" },
                ["review_event_count"] = new() { N = "3" },
                ["events_processed"] = new() { N = "4" },
                ["last_activity"] = new() { S = "2025-01-01T10:00:00Z" }
            } });

        var summary = await Create(db).GetDeveloperSummaryAsync("dev", CancellationToken.None);

        Assert.NotNull(summary);
        Assert.Equal(3.5, summary.TotalCommits);
        Assert.Equal(2, summary.TotalPullRequests);
        Assert.Equal(3.33, summary.AvgReviewTimeMinutes);
        Assert.Equal(4, summary.EventsProcessed);
        Assert.Equal(DateTimeKind.Utc, summary.LastActivity.Kind);
        await db.Received(1).GetItemAsync(Arg.Is<GetItemRequest>(r =>
            r.TableName == "developer_summary" && r.ConsistentRead == true && r.Key["developer_id"].S == "dev"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Summary_ReturnsNullOrDefaults_WhenValuesAreMissing()
    {
        var db = Substitute.For<IAmazonDynamoDB>();
        db.GetItemAsync(Arg.Any<GetItemRequest>(), Arg.Any<CancellationToken>()).Returns(
            new GetItemResponse(),
            new GetItemResponse { Item = new() { ["developer_id"] = new() { S = "dev" } } });
        var repository = Create(db);

        Assert.Null(await repository.GetDeveloperSummaryAsync("missing", CancellationToken.None));
        var summary = await repository.GetDeveloperSummaryAsync("dev", CancellationToken.None);
        Assert.NotNull(summary);
        Assert.Equal(0, summary.AvgReviewTimeMinutes);
        Assert.Equal(default, summary.LastActivity);
    }

    [Fact]
    public async Task Persist_ReviewUpdatesTotals_AndIgnoresOlderActivity()
    {
        var db = Substitute.For<IAmazonDynamoDB>();
        db.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .Returns(new TransactWriteItemsResponse());
        db.UpdateItemAsync(Arg.Any<UpdateItemRequest>(), Arg.Any<CancellationToken>())
            .Returns<UpdateItemResponse>(_ => throw new ConditionalCheckFailedException("older"));
        var ev = new ProcessedEvent
        {
            EventId = Guid.NewGuid().ToString(), DeveloperId = "dev", MetricType = "review_time_minutes",
            Value = 2.5, Timestamp = DateTime.UtcNow, ProcessedAt = DateTime.UtcNow
        };

        Assert.False(await Create(db).PersistIfNewAsync(ev, CancellationToken.None));
        await db.Received(1).TransactWriteItemsAsync(Arg.Is<TransactWriteItemsRequest>(r =>
            r.TransactItems[1].Update.UpdateExpression.Contains("review_time_total")
            && r.TransactItems[1].Update.ExpressionAttributeValues[":amount"].N == "2.5"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DuplicateWithoutPersistedEvent_FailsExplicitly()
    {
        var db = Substitute.For<IAmazonDynamoDB>();
        db.TransactWriteItemsAsync(Arg.Any<TransactWriteItemsRequest>(), Arg.Any<CancellationToken>())
            .Returns<TransactWriteItemsResponse>(_ => throw new TransactionCanceledException("duplicate")
            {
                CancellationReasons = [new CancellationReason { Code = "ConditionalCheckFailed" }]
            });
        db.GetItemAsync(Arg.Any<GetItemRequest>(), Arg.Any<CancellationToken>()).Returns(new GetItemResponse());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Create(db).PersistIfNewAsync(new ProcessedEvent { EventId = "id", DeveloperId = "dev", MetricType = "commits" }, CancellationToken.None));

        Assert.Contains("não encontrado", error.Message);
        await db.DidNotReceive().UpdateItemAsync(Arg.Any<UpdateItemRequest>(), Arg.Any<CancellationToken>());
    }
}
