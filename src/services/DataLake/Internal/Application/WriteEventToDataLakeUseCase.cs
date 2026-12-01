using System.Text.Json;

namespace DataLake.Internal.Application
{
    public class WriteEventToDataLakeUseCase
    {
        private readonly IDataLakeStorage _storage;

        public WriteEventToDataLakeUseCase(IDataLakeStorage storage)
        {
            _storage = storage;
        }

        // Chave determinística: reprocessar o mesmo evento sobrescreve o mesmo objeto.
        public static string BuildKey(string eventId, DateTime timestamp)
        {
            return $"events/dt={timestamp.ToUniversalTime():yyyy-MM-dd}/{eventId}.jsonl";
        }

        public async Task<string> ExecuteAsync(string messageBody, CancellationToken cancellationToken)
        {
            using var document = JsonDocument.Parse(messageBody);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Evento do data lake deve ser um objeto JSON.");

            if (!root.TryGetProperty("event_id", out var eventIdElement)
                || !Guid.TryParse(eventIdElement.GetString(), out var eventId))
                throw new InvalidDataException("event_id inválido.");

            if (!root.TryGetProperty("timestamp", out var timestampElement)
                || !timestampElement.TryGetDateTime(out var timestamp)
                || timestamp == default)
                throw new InvalidDataException("timestamp inválido.");

            var key = BuildKey(eventId.ToString(), timestamp);
            await _storage.WriteAsync(key, root.GetRawText() + "\n", cancellationToken);
            return key;
        }
    }
}
