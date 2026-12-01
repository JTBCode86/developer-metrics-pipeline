using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;

namespace DeveloperMetrics.Tests
{
    public class ProcessProcessedEventUseCaseTests
    {
        [Fact]
        public async Task ExecuteAsync_Should_Persist_Valid_Event()
        {
            var repository = new FakeDeveloperMetricsRepository();
            var useCase = new ProcessProcessedEventUseCase(repository);
            var ev = ValidEvent();

            var wasAlreadyProcessed = await useCase.ExecuteAsync(ev, CancellationToken.None);

            Assert.False(wasAlreadyProcessed);
            Assert.Same(ev, repository.PersistedEvent);
        }

        [Theory]
        [InlineData("", "commits", 1)]
        [InlineData("developer", "invalid", 1)]
        [InlineData("developer", "commits", -1)]
        [InlineData("developer", "commits", double.NaN)]
        [InlineData("developer", "review_time_minutes", 1441)]
        public async Task ExecuteAsync_Should_Reject_Invalid_Events(
            string developerId,
            string metricType,
            double value)
        {
            var repository = new FakeDeveloperMetricsRepository();
            var useCase = new ProcessProcessedEventUseCase(repository);
            var ev = ValidEvent();
            ev.DeveloperId = developerId;
            ev.MetricType = metricType;
            ev.Value = value;

            await Assert.ThrowsAsync<InvalidDataException>(() => useCase.ExecuteAsync(ev, CancellationToken.None));

            Assert.Null(repository.PersistedEvent);
        }

        [Fact]
        public async Task ExecuteAsync_Should_Reject_Invalid_Event_Id()
        {
            var repository = new FakeDeveloperMetricsRepository();
            var useCase = new ProcessProcessedEventUseCase(repository);
            var ev = ValidEvent();
            ev.EventId = "not-a-uuid";

            await Assert.ThrowsAsync<InvalidDataException>(() => useCase.ExecuteAsync(ev, CancellationToken.None));

            Assert.Null(repository.PersistedEvent);
        }

        private static ProcessedEvent ValidEvent()
        {
            return new ProcessedEvent
            {
                EventId = Guid.NewGuid().ToString(),
                DeveloperId = "developer",
                MetricType = "commits",
                Value = 1,
                Timestamp = DateTime.UtcNow
            };
        }

        private sealed class FakeDeveloperMetricsRepository : IDeveloperMetricsRepository
        {
            public ProcessedEvent? PersistedEvent { get; private set; }

            public Task<bool> PersistIfNewAsync(ProcessedEvent ev, CancellationToken cancellationToken)
            {
                PersistedEvent = ev;
                return Task.FromResult(false);
            }

            public Task<IReadOnlyList<ProcessedEvent>> GetDeveloperEventsAsync(
                string developerId,
                CancellationToken cancellationToken)
            {
                return Task.FromResult<IReadOnlyList<ProcessedEvent>>(Array.Empty<ProcessedEvent>());
            }

            public Task<DeveloperSummary?> GetDeveloperSummaryAsync(
                string developerId,
                CancellationToken cancellationToken)
            {
                return Task.FromResult<DeveloperSummary?>(null);
            }
        }
    }
}
