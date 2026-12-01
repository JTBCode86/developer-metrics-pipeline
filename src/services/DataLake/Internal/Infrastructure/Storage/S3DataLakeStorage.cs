using Amazon.S3;
using Amazon.S3.Model;
using DataLake.Internal.Application;

namespace DataLake.Internal.Infrastructure.Storage
{
    public class S3DataLakeStorage : IDataLakeStorage
    {
        private readonly IAmazonS3 _s3;
        private readonly string _bucketName;

        public S3DataLakeStorage(IAmazonS3 s3, IConfiguration configuration)
        {
            _s3 = s3;
            _bucketName = configuration["DataLakeSettings:BucketName"] ?? "developer-metrics-datalake";
        }

        public Task WriteAsync(string key, string jsonLine, CancellationToken cancellationToken)
        {
            return _s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = key,
                ContentBody = jsonLine,
                ContentType = "application/x-ndjson"
            }, cancellationToken);
        }
    }
}
