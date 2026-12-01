using System.Text.Json.Serialization;

namespace Aggregator.Internal.Application
{
    public record ReconciliationResult(
        [property: JsonPropertyName("from")] DateOnly From,
        [property: JsonPropertyName("to")] DateOnly To,
        [property: JsonPropertyName("dry_run")] bool DryRun,
        [property: JsonPropertyName("events_in_database")] int EventsInDatabase,
        [property: JsonPropertyName("events_in_lake")] int EventsInLake,
        [property: JsonPropertyName("missing")] int Missing,
        [property: JsonPropertyName("republished")] int Republished,
        [property: JsonPropertyName("failed")] int Failed);

    // Compara o DynamoDB (fonte de verdade) com o data lake e reenvia o que falta.
    // Reenviar é seguro: o objeto no S3 tem chave determinística (event_id), então o DataLake apenas o sobrescreve.
    public class ReconcileDataLakeUseCase
    {
        private readonly IEventScanner _scanner;
        private readonly IDataLakeReader _reader;
        private readonly IDataLakePublisher _publisher;
        private readonly ILogger<ReconcileDataLakeUseCase>? _logger;

        public ReconcileDataLakeUseCase(
            IEventScanner scanner,
            IDataLakeReader reader,
            IDataLakePublisher publisher,
            ILogger<ReconcileDataLakeUseCase>? logger = null)
        {
            _scanner = scanner;
            _reader = reader;
            _publisher = publisher;
            _logger = logger;
        }

        public async Task<ReconciliationResult> ExecuteAsync(
            DateOnly from,
            DateOnly to,
            bool dryRun,
            CancellationToken cancellationToken)
        {
            if (to < from)
                throw new ArgumentException("'to' não pode ser anterior a 'from'.");
            if (to.DayNumber - from.DayNumber + 1 > QueryDataLakeUseCase.MaxRangeDays)
                throw new ArgumentException($"O período máximo é de {QueryDataLakeUseCase.MaxRangeDays} dias.");

            var inLake = new HashSet<string>(StringComparer.Ordinal);
            await foreach (var ev in _reader.ReadAsync(from, to, cancellationToken))
                inLake.Add(ev.EventId);

            int inDatabase = 0, missing = 0, republished = 0, failed = 0;
            await foreach (var ev in _scanner.ScanAsync(from, to, cancellationToken))
            {
                inDatabase++;
                if (inLake.Contains(ev.EventId))
                    continue;

                missing++;
                if (dryRun)
                    continue;

                try
                {
                    await _publisher.PublishAsync(ev, cancellationToken);
                    republished++;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failed++;
                    _logger?.LogWarning(exception, "Reconciliação: falha ao reenviar o evento {EventId}.", ev.EventId);
                }
            }

            _logger?.LogInformation(
                "Reconciliação {From}..{To}: {InDatabase} no banco, {InLake} no lake, {Missing} faltando, {Republished} reenviados, {Failed} falhas.",
                from, to, inDatabase, inLake.Count, missing, republished, failed);

            return new ReconciliationResult(from, to, dryRun, inDatabase, inLake.Count, missing, republished, failed);
        }
    }
}
