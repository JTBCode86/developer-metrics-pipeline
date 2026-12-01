using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;
using NSubstitute;

namespace DeveloperMetrics.Tests
{
    public class GetDeveloperUseCasesTests
    {
        [Fact]
        public async Task GetDeveloperEvents_Should_Return_The_Repository_Events()
        {
            var repository = Substitute.For<IDeveloperMetricsRepository>();
            IReadOnlyList<ProcessedEvent> events =
            [
                new ProcessedEvent { EventId = "1", DeveloperId = "jean", MetricType = "commits", Value = 1 }
            ];
            repository.GetDeveloperEventsAsync("jean", Arg.Any<CancellationToken>()).Returns(events);

            var result = await new GetDeveloperEventsUseCase(repository).ExecuteAsync("jean", CancellationToken.None);

            Assert.Same(events, result);
        }

        [Fact]
        public async Task GetDeveloperSummary_Should_Return_Null_When_Developer_Is_Unknown()
        {
            var repository = Substitute.For<IDeveloperMetricsRepository>();
            repository.GetDeveloperSummaryAsync("ninguem", Arg.Any<CancellationToken>())
                .Returns((DeveloperSummary?)null);

            var result = await new GetDeveloperSummaryUseCase(repository).ExecuteAsync("ninguem", CancellationToken.None);

            Assert.Null(result);
        }
    }
}
