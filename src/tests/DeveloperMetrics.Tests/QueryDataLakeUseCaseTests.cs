using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;

namespace DeveloperMetrics.Tests
{
    public class QueryDataLakeUseCaseTests
    {
        private static ProcessedEvent Event(string id, string developer, string metric, double value, string timestamp) => new()
        {
            EventId = id,
            DeveloperId = developer,
            MetricType = metric,
            Value = value,
            Timestamp = DateTime.Parse(timestamp, null, System.Globalization.DateTimeStyles.RoundtripKind)
        };

        private static readonly DateOnly Day = new(2026, 5, 19);

        [Fact]
        public async Task Execute_Should_Filter_By_Developer_And_Metric_And_Sum_Totals()
        {
            var reader = new FakeReader(
                Event("1", "jean", "commits", 5, "2026-05-19T10:00:00Z"),
                Event("2", "jean", "commits", 12, "2026-05-19T10:15:00Z"),
                Event("3", "jean", "pull_requests", 1, "2026-05-19T10:30:00Z"),
                Event("4", "ana", "commits", 20, "2026-05-19T09:00:00Z"));
            var useCase = new QueryDataLakeUseCase(reader);

            var all = await useCase.ExecuteAsync(Day, Day, "jean", null, CancellationToken.None);
            var commits = await useCase.ExecuteAsync(Day, Day, "jean", "commits", CancellationToken.None);

            Assert.Equal(3, all.Matched);
            Assert.Equal(new[] { "commits", "pull_requests" }, all.Totals.Select(t => t.MetricType));
            Assert.Equal(2, commits.Totals.Single().Count);
            Assert.Equal(17, commits.Totals.Single().Sum);
            Assert.Equal(new[] { "2", "1" }, commits.Events.Select(e => e.EventId));
        }

        [Fact]
        public async Task Execute_Should_Total_All_Matches_But_List_Only_Newest_Events()
        {
            var events = Enumerable.Range(0, QueryDataLakeUseCase.MaxListedEvents + 5)
                .Select(i => Event(i.ToString("D4"), "jean", "commits", 1, DateTime.UtcNow.Date.AddMinutes(i).ToString("O")))
                .ToArray();
            var useCase = new QueryDataLakeUseCase(new FakeReader(events));

            var result = await useCase.ExecuteAsync(Day, Day, null, null, CancellationToken.None);

            Assert.Equal(QueryDataLakeUseCase.MaxListedEvents + 5, result.Matched);
            Assert.Equal(QueryDataLakeUseCase.MaxListedEvents + 5, result.Totals.Single().Sum);
            Assert.Equal(QueryDataLakeUseCase.MaxListedEvents, result.Events.Count);
            Assert.True(result.EventsTruncated);
        }

        [Theory]
        [InlineData("2026-05-20", "2026-05-19", null)]
        [InlineData("2026-01-01", "2026-03-01", null)]
        [InlineData("2026-05-19", "2026-05-19", "bugs")]
        public async Task Execute_Should_Reject_Invalid_Queries_Without_Reading_The_Lake(string from, string to, string? metric)
        {
            var reader = new FakeReader();
            var useCase = new QueryDataLakeUseCase(reader);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                useCase.ExecuteAsync(DateOnly.Parse(from), DateOnly.Parse(to), null, metric, CancellationToken.None));

            Assert.False(reader.WasRead);
        }

        private sealed class FakeReader : IDataLakeReader
        {
            private readonly ProcessedEvent[] _events;
            public bool WasRead { get; private set; }

            public FakeReader(params ProcessedEvent[] events) => _events = events;

            public async IAsyncEnumerable<ProcessedEvent> ReadAsync(
                DateOnly from, DateOnly to, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
            {
                WasRead = true;
                foreach (var ev in _events)
                {
                    await Task.Yield();
                    yield return ev;
                }
            }
        }
    }
}
