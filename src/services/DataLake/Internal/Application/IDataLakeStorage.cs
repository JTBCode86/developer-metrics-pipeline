namespace DataLake.Internal.Application
{
    public interface IDataLakeStorage
    {
        Task WriteAsync(string key, string jsonLine, CancellationToken cancellationToken);
    }
}
