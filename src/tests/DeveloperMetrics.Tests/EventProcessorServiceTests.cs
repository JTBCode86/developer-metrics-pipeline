using Xunit;
using Processor.Internal.Application;
using Processor.Internal.Domain;
using Aggregator.Internal.Domain;
using System.Text.Json;

namespace DeveloperMetrics.Tests
{
    public class EventProcessorServiceTests
    {
        private readonly EventProcessorService _service;

        public EventProcessorServiceTests()
        {
            _service = new EventProcessorService();
        }

        [Fact]
        public void Validate_Should_Return_True_When_Event_Is_Valid()
        {
            var rawEvent = ValidEvent();
            var (isValid, _) = _service.Validate(rawEvent);
            Assert.True(isValid);
        }

        [Theory]
        [InlineData("", "commits")]
        [InlineData("jean-dev", "")]
        [InlineData("jean-dev", "commit")]
        public void Validate_Should_Return_False_When_Required_Fields_Are_Missing_Or_Invalid(string devId, string metric)
        {
            var rawEvent = ValidEvent();
            rawEvent.DeveloperId = devId;
            rawEvent.MetricType = metric;
            var (isValid, _) = _service.Validate(rawEvent);
            Assert.False(isValid);
        }

        [Fact]
        public void Validate_Should_Reject_Invalid_Event_Id()
        {
            var rawEvent = ValidEvent();
            rawEvent.EventId = "not-a-uuid";

            Assert.False(_service.Validate(rawEvent).isValid);
        }

        [Theory]
        [InlineData(-1, "commits")]
        [InlineData(1441, "review_time_minutes")]
        [InlineData(double.NaN, "commits")]
        public void Validate_Should_Reject_Invalid_Values(double value, string metricType)
        {
            var rawEvent = ValidEvent();
            rawEvent.Value = value;
            rawEvent.MetricType = metricType;

            Assert.False(_service.Validate(rawEvent).isValid);
        }

        [Fact]
        public void Deserialize_Should_Reject_Events_Without_Value()
        {
            const string json = """{"event_id":"11111111-1111-4111-8111-111111111111","developer_id":"dev","metric_type":"commits","timestamp":"2025-01-01T00:00:00Z"}""";

            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<RawEvent>(json));
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Aggregator.Internal.Domain.ProcessedEvent>(json));
        }

        [Fact]
        public void Deserialize_Should_Accept_Explicit_Zero_Value()
        {
            const string json = """{"event_id":"11111111-1111-4111-8111-111111111111","developer_id":"dev","metric_type":"commits","value":0,"timestamp":"2025-01-01T00:00:00Z"}""";

            var raw = JsonSerializer.Deserialize<RawEvent>(json);
            var processed = JsonSerializer.Deserialize<Aggregator.Internal.Domain.ProcessedEvent>(json);

            Assert.NotNull(raw);
            Assert.True(_service.Validate(raw).isValid);
            Assert.NotNull(processed);
            Assert.Equal(0, processed.Value);
        }

        [Fact]
        public void Validate_Should_Reject_Missing_Or_Future_Timestamp()
        {
            var missingTimestamp = ValidEvent();
            missingTimestamp.Timestamp = default;
            var futureTimestamp = ValidEvent();
            futureTimestamp.Timestamp = DateTime.UtcNow.AddMinutes(1);

            Assert.False(_service.Validate(missingTimestamp).isValid);
            Assert.False(_service.Validate(futureTimestamp).isValid);
        }

        [Fact]
        public void Transform_Should_Map_Values_Correctly()
        {
            var rawEvent = ValidEvent();
            rawEvent.Value = 10;
            var instanceId = "test-instance";

            var processed = _service.Transform(rawEvent, instanceId);

            Assert.Equal("jean-dev", processed.DeveloperId);
            Assert.Equal(10, processed.Value);
            Assert.Equal("test-instance", processed.ProcessorId);
        }

        [Theory]
        [InlineData("commits", "total_commits")]
        [InlineData("pull_requests", "total_pull_requests")]
        [InlineData("review_time_minutes", "review_time_total")]
        public void Aggregator_Should_Map_To_Correct_Summary_Attribute(string metricType, string expectedAttribute)
        {
            Assert.Equal(expectedAttribute, AggregatorLogic.GetSummaryAttribute(metricType));
        }

        [Fact]
        public void DeveloperSummary_Should_Aggregate_Review_Average_And_Latest_Activity()
        {
            var summary = new DeveloperSummary();
            var earlierActivity = DateTime.UtcNow.AddMinutes(-2);
            var laterActivity = DateTime.UtcNow.AddMinutes(-1);

            summary.UpdateMetrics("review_time_minutes", 30, laterActivity);
            summary.UpdateMetrics("review_time_minutes", 60, earlierActivity);
            summary.UpdateMetrics("commits", 2, earlierActivity);

            Assert.Equal(90, summary.ReviewTimeTotal);
            Assert.Equal(2, summary.ReviewEventCount);
            Assert.Equal(45, summary.AvgReviewTimeMinutes);
            Assert.Equal(3, summary.EventsProcessed);
            Assert.Equal(laterActivity, summary.LastActivity);
        }

        private static RawEvent ValidEvent()
        {
            return new RawEvent
            {
                EventId = Guid.NewGuid().ToString(),
                DeveloperId = "jean-dev",
                MetricType = "commits",
                Value = 1,
                Timestamp = DateTime.UtcNow
            };
        }
    }
}