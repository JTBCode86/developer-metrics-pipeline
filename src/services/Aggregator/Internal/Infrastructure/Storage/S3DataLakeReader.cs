using System.Runtime.CompilerServices;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Aggregator.Internal.Application;
using Aggregator.Internal.Domain;

namespace Aggregator.Internal.Infrastructure.Storage
{
    public class S3DataLakeReader : IDataLakeReader
    {
        private readonly IAmazonS3 _s3;
        private readonly string _bucketName;
        private readonly ILogger<S3DataLakeReader> _logger;

        public S3DataLakeReader(IAmazonS3 s3, IConfiguration configuration, ILogger<S3DataLakeReader> logger)
        {
            _s3 = s3;
            _logger = logger;
            _bucketName = configuration["DataLakeSettings:BucketName"] ?? "developer-metrics-datalake";
        }

        public async IAsyncEnumerable<ProcessedEvent> ReadAsync(
            DateOnly from,
            DateOnly to,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var day = from; day <= to; day = day.AddDays(1))
            {
                var prefix = $"events/dt={day:yyyy-MM-dd}/";
                string? continuationToken = null;

                do
                {
                    var page = await _s3.ListObjectsV2Async(new ListObjectsV2Request
                    {
                        BucketName = _bucketName,
                        Prefix = prefix,
                        ContinuationToken = continuationToken
                    }, cancellationToken);

                    foreach (var item in page.S3Objects ?? [])
                    {
                        using var response = await _s3.GetObjectAsync(_bucketName, item.Key, cancellationToken);
                        using var reader = new StreamReader(response.ResponseStream);

                        string? line;
                        while ((line = await reader.ReadLineAsync(cancellationToken)) != null)
                        {
                            if (string.IsNullOrWhiteSpace(line))
                                continue;

                            var ev = TryParse(line, item.Key);
                            if (ev != null)
                                yield return ev;
                        }
                    }

                    continuationToken = page.IsTruncated == true ? page.NextContinuationToken : null;
                } while (continuationToken != null);
            }
        }

        private ProcessedEvent? TryParse(string line, string key)
        {
            try
            {
                return JsonSerializer.Deserialize<ProcessedEvent>(line);
            }
            catch (JsonException exception)
            {
                _logger.LogWarning(exception, "Objeto do data lake ignorado por conteúdo inválido: {Key}", key);
                return null;
            }
        }
    }
}
