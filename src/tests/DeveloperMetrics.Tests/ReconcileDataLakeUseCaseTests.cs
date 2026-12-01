using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;

namespace DeveloperMetrics.Tests
{
    public class ReconcileDataLakeUseCaseTests
    {
        private static readonly DateOnly Day = new(2026, 5, 19);

        private static ProcessedEvent Event(string id) => new() { EventId = id, DeveloperId = "jean", MetricType = "commits", Value = 1 };

        [Fact]
        public async Task Should_Republish_Only_Events_Missing_From_The_Lake()
        {
            var publisher = new RecordingPublisher();
            var useCase = new ReconcileDataLakeUseCase(
                new FakeScanner(Event("a"), Event("b"), Event("c")),
                new FakeLakeReader(Event("a")),
                publisher);

            var result = await useCase.ExecuteAsync(Day, Day, dryRun: false, CancellationToken.None);

            Assert.Equal(["b", "c"], publisher.Published);
            Assert.Equal((3, 1, 2, 2, 0), (result.EventsInDatabase, result.EventsInLake, result.Missing, result.Republished, result.Failed));
        }

        [Fact]
        public async Task DryRun_Should_Report_Missing_Without_Publishing()
        {
            var publisher = new RecordingPublisher();
            var useCase = new ReconcileDataLakeUseCase(new FakeScanner(Event("a")), new FakeLakeReader(), publisher);

            var result = await useCase.ExecuteAsync(Day, Day, dryRun: true, CancellationToken.None);

            Assert.Empty(publisher.Published);
            Assert.Equal((1, 0), (result.Missing, result.Republished));
        }

        [Fact]
        public async Task Should_Count_Failures_And_Keep_Going()
        {
            var publisher = new RecordingPublisher { FailFor = "a" };
            var useCase = new ReconcileDataLakeUseCase(new FakeScanner(Event("a"), Event("b")), new FakeLakeReader(), publisher);

            var result = await useCase.ExecuteAsync(Day, Day, dryRun: false, CancellationToken.None);

            Assert.Equal(["b"], publisher.Published);
            Assert.Equal((2, 1, 1), (result.Missing, result.Republished, result.Failed));
        }

        [Fact]
        public async Task Should_Reject_Invalid_Ranges()
        {
            var useCase = new ReconcileDataLakeUseCase(new FakeScanner(), new FakeLakeReader(), new RecordingPublisher());

            await Assert.ThrowsAsync<ArgumentException>(() => useCase.ExecuteAsync(Day, Day.AddDays(-1), false, CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => useCase.ExecuteAsync(Day, Day.AddDays(31), false, CancellationToken.None));
        }

        private sealed class FakeScanner(params ProcessedEvent[] events) : IEventScanner
        {
            public async IAsyncEnumerable<ProcessedEvent> ScanAsync(DateOnly from, DateOnly to, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
            {
                foreach (var ev in events)
                    yield return ev;
                await Task.CompletedTask;
            }
        }

        private sealed class FakeLakeReader(params ProcessedEvent[] events) : IDataLakeReader
        {
            public async IAsyncEnumerable<ProcessedEvent> ReadAsync(DateOnly from, DateOnly to, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
            {
                foreach (var ev in events)
                    yield return ev;
                await Task.CompletedTask;
            }
        }

        private sealed class RecordingPublisher : IDataLakePublisher
        {
            public List<string> Published { get; } = [];
            public string? FailFor { get; init; }

            public Task PublishAsync(ProcessedEvent ev, CancellationToken cancellationToken)
            {
                if (ev.EventId == FailFor)
                    throw new InvalidOperationException("SQS indisponível");
                Published.Add(ev.EventId);
                return Task.CompletedTask;
            }
        }
    }
}
