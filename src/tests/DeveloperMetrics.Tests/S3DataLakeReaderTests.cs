using System.Text;
using Aggregator.Internal.Domain;
using Aggregator.Internal.Infrastructure.Storage;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace DeveloperMetrics.Tests
{
    public class S3DataLakeReaderTests
    {
        private const string Bucket = "test-bucket";

        private static string Line(string id) =>
            $"{{\"event_id\":\"{id}\",\"developer_id\":\"jean\",\"metric_type\":\"commits\",\"value\":1,\"timestamp\":\"2026-05-19T10:00:00Z\"}}";

        private static GetObjectResponse Object(string content) => new()
        {
            ResponseStream = new MemoryStream(Encoding.UTF8.GetBytes(content))
        };

        private static (S3DataLakeReader Reader, IAmazonS3 S3) Create()
        {
            var s3 = Substitute.For<IAmazonS3>();
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["DataLakeSettings:BucketName"] = Bucket })
                .Build();
            return (new S3DataLakeReader(s3, configuration, NullLogger<S3DataLakeReader>.Instance), s3);
        }

        private static async Task<List<ProcessedEvent>> ReadAll(S3DataLakeReader reader, DateOnly from, DateOnly to)
        {
            var events = new List<ProcessedEvent>();
            await foreach (var ev in reader.ReadAsync(from, to, CancellationToken.None))
                events.Add(ev);
            return events;
        }

        [Fact]
        public async Task ReadAsync_Should_List_Each_Day_Partition_In_The_Range()
        {
            var (reader, s3) = Create();
            s3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
                .Returns(new ListObjectsV2Response { S3Objects = [] });

            var events = await ReadAll(reader, new DateOnly(2026, 5, 19), new DateOnly(2026, 5, 21));

            Assert.Empty(events);
            foreach (var day in new[] { "2026-05-19", "2026-05-20", "2026-05-21" })
            {
                await s3.Received(1).ListObjectsV2Async(
                    Arg.Is<ListObjectsV2Request>(r => r.BucketName == Bucket && r.Prefix == $"events/dt={day}/"),
                    Arg.Any<CancellationToken>());
            }
        }

        [Fact]
        public async Task ReadAsync_Should_Follow_Pagination_And_Skip_Invalid_Lines()
        {
            var (reader, s3) = Create();
            s3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
                .Returns(
                    new ListObjectsV2Response
                    {
                        S3Objects = [new S3Object { Key = "events/dt=2026-05-19/a.jsonl" }],
                        IsTruncated = true,
                        NextContinuationToken = "page-2"
                    },
                    new ListObjectsV2Response
                    {
                        S3Objects = [new S3Object { Key = "events/dt=2026-05-19/b.jsonl" }],
                        IsTruncated = false
                    });
            s3.GetObjectAsync(Bucket, "events/dt=2026-05-19/a.jsonl", Arg.Any<CancellationToken>())
                .Returns(_ => Object(Line("a") + "\n\nnot-json\n"));
            s3.GetObjectAsync(Bucket, "events/dt=2026-05-19/b.jsonl", Arg.Any<CancellationToken>())
                .Returns(_ => Object(Line("b") + "\n"));

            var events = await ReadAll(reader, new DateOnly(2026, 5, 19), new DateOnly(2026, 5, 19));

            Assert.Equal(["a", "b"], events.Select(e => e.EventId));
            await s3.Received(1).ListObjectsV2Async(
                Arg.Is<ListObjectsV2Request>(r => r.ContinuationToken == "page-2"),
                Arg.Any<CancellationToken>());
        }
    }
}
