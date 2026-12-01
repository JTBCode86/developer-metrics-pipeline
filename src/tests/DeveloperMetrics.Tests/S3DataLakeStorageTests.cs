using Amazon.S3;
using Amazon.S3.Model;
using DataLake.Internal.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using NSubstitute;

namespace DeveloperMetrics.Tests
{
    public class S3DataLakeStorageTests
    {
        private static IConfiguration Configuration(string? bucket)
        {
            var values = new Dictionary<string, string?>();
            if (bucket is not null)
                values["DataLakeSettings:BucketName"] = bucket;
            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }

        [Theory]
        [InlineData("custom-bucket", "custom-bucket")]
        [InlineData(null, "developer-metrics-datalake")]
        public async Task WriteAsync_Should_Put_Json_Line_In_The_Configured_Bucket(string? configured, string expected)
        {
            var s3 = Substitute.For<IAmazonS3>();
            var storage = new S3DataLakeStorage(s3, Configuration(configured));

            await storage.WriteAsync("events/dt=2026-05-19/a.jsonl", "{\"a\":1}\n", CancellationToken.None);

            await s3.Received(1).PutObjectAsync(
                Arg.Is<PutObjectRequest>(r =>
                    r.BucketName == expected
                    && r.Key == "events/dt=2026-05-19/a.jsonl"
                    && r.ContentBody == "{\"a\":1}\n"
                    && r.ContentType == "application/x-ndjson"),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task WriteAsync_Should_Propagate_S3_Failures_So_The_Message_Is_Retried()
        {
            var s3 = Substitute.For<IAmazonS3>();
            s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
                .Returns<PutObjectResponse>(_ => throw new AmazonS3Exception("indisponível"));
            var storage = new S3DataLakeStorage(s3, Configuration(null));

            await Assert.ThrowsAsync<AmazonS3Exception>(
                () => storage.WriteAsync("k", "{}\n", CancellationToken.None));
        }
    }
}
