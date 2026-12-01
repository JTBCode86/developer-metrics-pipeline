using Aggregator.Internal.Domain;
using Aggregator.Internal.Infrastructure.Persistence;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using Microsoft.Extensions.Configuration;

namespace DeveloperMetrics.Tests;

public class DynamoDeveloperMetricsRepositoryTests
{
    [Fact]
    public async Task Duplicate_Repairs_LastActivity_Using_The_Persisted_Event()
    {
        using var db = new RecoveryDynamo();
        var repository = new DynamoDeveloperMetricsRepository(db, new ConfigurationBuilder().Build());
        var original = new ProcessedEvent
        {
            EventId = Guid.NewGuid().ToString(),
            DeveloperId = "original",
            MetricType = "commits",
            Value = 1,
            Timestamp = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            ProcessedAt = DateTime.UtcNow
        };

        await Assert.ThrowsAsync<InternalServerErrorException>(
            () => repository.PersistIfNewAsync(original, CancellationToken.None));

        var conflictingDuplicate = new ProcessedEvent
        {
            EventId = original.EventId,
            DeveloperId = "different",
            MetricType = "commits",
            Value = 9,
            Timestamp = original.Timestamp.AddDays(1),
            ProcessedAt = original.ProcessedAt
        };
        Assert.True(await repository.PersistIfNewAsync(conflictingDuplicate, CancellationToken.None));

        Assert.NotNull(db.LastUpdate);
        Assert.Equal("original", db.LastUpdate.Key["developer_id"].S);
        Assert.Equal("2025-01-01T00:00:00.0000000Z", db.LastUpdate.ExpressionAttributeValues[":activity"].S);
        Assert.True(db.ReadWasConsistent);
    }

    private sealed class RecoveryDynamo : AmazonDynamoDBClient
    {
        private Dictionary<string, AttributeValue>? _event;
        private int _updates;

        public RecoveryDynamo()
            : base(new AnonymousAWSCredentials(), new AmazonDynamoDBConfig { ServiceURL = "http://localhost:4566" })
        {
        }

        public UpdateItemRequest? LastUpdate { get; private set; }
        public bool ReadWasConsistent { get; private set; }

        public override Task<TransactWriteItemsResponse> TransactWriteItemsAsync(
            TransactWriteItemsRequest request, CancellationToken cancellationToken = default)
        {
            if (_event is not null)
                throw new TransactionCanceledException("Duplicate")
                {
                    CancellationReasons = new List<CancellationReason> { new() { Code = "ConditionalCheckFailed" } }
                };
            _event = request.TransactItems[0].Put.Item;
            return Task.FromResult(new TransactWriteItemsResponse());
        }

        public override Task<GetItemResponse> GetItemAsync(GetItemRequest request, CancellationToken cancellationToken = default)
        {
            ReadWasConsistent = request.ConsistentRead == true;
            return Task.FromResult(new GetItemResponse { Item = _event });
        }

        public override Task<UpdateItemResponse> UpdateItemAsync(UpdateItemRequest request, CancellationToken cancellationToken = default)
        {
            if (_updates++ == 0)
                throw new InternalServerErrorException("Transient failure");
            LastUpdate = request;
            return Task.FromResult(new UpdateItemResponse());
        }
    }
}
