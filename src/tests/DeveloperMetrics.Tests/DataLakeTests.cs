using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;
using DataLake.Internal.Application;
using System.Text.Json;

namespace DeveloperMetrics.Tests
{
    public class DataLakeTests
    {
        [Fact]
        public async Task WriteEvent_Should_Partition_By_Event_Date_And_Write_One_Json_Line()
        {
            var storage = new FakeStorage();
            var useCase = new WriteEventToDataLakeUseCase(storage);
            var eventId = Guid.NewGuid();
            var body = $"{{\"event_id\":\"{eventId}\",\"timestamp\":\"2025-03-05T23:30:00Z\",\"value\":1}}";

            var key = await useCase.ExecuteAsync(body, CancellationToken.None);

            Assert.Equal($"events/dt=2025-03-05/{eventId}.jsonl", key);
            Assert.Equal(key, storage.Key);
            Assert.EndsWith("\n", storage.Content);
            Assert.Equal(1, storage.Content!.Count(character => character == '\n'));
        }

        [Theory]
        [InlineData("{\"event_id\":\"x\",\"timestamp\":\"2025-03-05T10:00:00Z\"}")]
        [InlineData("{\"event_id\":\"3f2504e0-4f89-11d3-9a0c-0305e82c3301\"}")]
        [InlineData("[]")]
        public async Task WriteEvent_Should_Reject_Invalid_Messages(string body)
        {
            var storage = new FakeStorage();
            var useCase = new WriteEventToDataLakeUseCase(storage);

            await Assert.ThrowsAnyAsync<Exception>(() => useCase.ExecuteAsync(body, CancellationToken.None));

            Assert.Null(storage.Key);
        }

        [Fact]
        public async Task Aggregator_Should_Publish_New_Events_And_Ignore_Publish_Failures()
        {
            var publisher = new FakePublisher { Fail = true };
            var useCase = new ProcessProcessedEventUseCase(new FakeRepository(wasAlreadyProcessed: false), publisher);

            var wasAlreadyProcessed = await useCase.ExecuteAsync(ValidEvent(), CancellationToken.None);

            Assert.False(wasAlreadyProcessed);
            Assert.Equal(1, publisher.Attempts);
        }

        [Fact]
        public async Task Aggregator_Should_Not_Publish_Duplicates()
        {
            var publisher = new FakePublisher();
            var useCase = new ProcessProcessedEventUseCase(new FakeRepository(wasAlreadyProcessed: true), publisher);

            await useCase.ExecuteAsync(ValidEvent(), CancellationToken.None);

            Assert.Equal(0, publisher.Attempts);
        }

        private static ProcessedEvent ValidEvent() => new()
        {
            EventId = Guid.NewGuid().ToString(),
            DeveloperId = "developer",
            MetricType = "commits",
            Value = 1,
            Timestamp = DateTime.UtcNow
        };

        private sealed class FakeStorage : IDataLakeStorage
        {
            public string? Key { get; private set; }
            public string? Content { get; private set; }

            public Task WriteAsync(string key, string jsonLine, CancellationToken cancellationToken)
            {
                Key = key;
                Content = jsonLine;
                return Task.CompletedTask;
            }
        }

        private sealed class FakePublisher : IDataLakePublisher
        {
            public bool Fail { get; init; }
            public int Attempts { get; private set; }

            public Task PublishAsync(ProcessedEvent ev, CancellationToken cancellationToken)
            {
                Attempts++;
                return Fail ? throw new InvalidOperationException("sqs indisponível") : Task.CompletedTask;
            }
        }

        private sealed class FakeRepository : IDeveloperMetricsRepository
        {
            private readonly bool _wasAlreadyProcessed;

            public FakeRepository(bool wasAlreadyProcessed) => _wasAlreadyProcessed = wasAlreadyProcessed;

            public Task<bool> PersistIfNewAsync(ProcessedEvent ev, CancellationToken cancellationToken)
                => Task.FromResult(_wasAlreadyProcessed);

            public Task<IReadOnlyList<ProcessedEvent>> GetDeveloperEventsAsync(string developerId, CancellationToken cancellationToken)
                => Task.FromResult<IReadOnlyList<ProcessedEvent>>(Array.Empty<ProcessedEvent>());

            public Task<DeveloperSummary?> GetDeveloperSummaryAsync(string developerId, CancellationToken cancellationToken)
                => Task.FromResult<DeveloperSummary?>(null);
        }
    }
}
