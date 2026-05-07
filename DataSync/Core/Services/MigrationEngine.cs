using System.Diagnostics;
using DataSync.Core.Models;

namespace DataSync.Core.Services;

public sealed class MigrationEngine : IDatabaseMigrator
{
    public Task<bool> TestConnectionAsync(ConnectionConfig config)
        => MigratorFactory.GetProvider(config.DbType).TestConnectionAsync(config);

    public Task<IEnumerable<TableInfo>> GetSchemaAsync(ConnectionConfig config)
        => MigratorFactory.GetProvider(config.DbType).GetSchemaAsync(config);

    public Task CreateDatabaseIfNotExistsAsync(ConnectionConfig config)
        => MigratorFactory.GetProvider(config.DbType).CreateDatabaseIfNotExistsAsync(config);

    public async Task MigrateTableAsync(
        ConnectionConfig source,
        ConnectionConfig target,
        string tableName,
        IProgress<MigrationProgress> progress,
        MigrationMode mode = MigrationMode.InsertNew,
        CancellationToken ct = default)
    {
        var src = MigratorFactory.GetProvider(source.DbType);
        var dst = MigratorFactory.GetProvider(target.DbType);

        Report(progress, tableName, 0, $"Lendo schema de '{tableName}'...", LogLevel.Info);

        var schema     = await src.GetTableSchemaAsync(source, tableName);
        long totalRows = await src.GetTableRowCountAsync(source, tableName);

        Report(progress, tableName, 0, $"Criando tabela '{tableName}' no destino...", LogLevel.Info);
        await dst.CreateTableIfNotExistsAsync(target, tableName, schema, source.DbType);

        if (mode == MigrationMode.TruncateFirst)
        {
            Report(progress, tableName, 0, $"Truncando '{tableName}' no destino...", LogLevel.Info);
            await dst.TruncateTableAsync(target, tableName);
        }

        const int batchSize = 5_000;
        long      processed = 0;
        var       sw        = Stopwatch.StartNew();
        var       rawBatches = src.ReadTableBatchesAsync(source, tableName, batchSize, ct);

        async IAsyncEnumerable<object?[][]> WithProgress(
            IAsyncEnumerable<object?[][]> source2,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            await foreach (var batch in source2.WithCancellation(token))
            {
                processed += batch.Length;
                var pct = totalRows > 0 ? (double)processed / totalRows * 100 : 50;

                Report(progress, tableName, pct,
                    $"{tableName}: {processed:N0} de {(totalRows > 0 ? totalRows.ToString("N0") : "?")} linhas",
                    LogLevel.Info, processed, totalRows);

                yield return batch;
            }
        }

        await dst.BulkWriteAllAsync(target, tableName, schema, WithProgress(rawBatches, ct), ct);

        Report(progress, tableName, 100,
            $"'{tableName}' concluída: {processed:N0} linhas em {sw.Elapsed.TotalSeconds:F1}s",
            LogLevel.Success, processed, processed);
    }

    public async Task MigrateIndexesAsync(
        ConnectionConfig source,
        ConnectionConfig target,
        string tableName,
        IProgress<MigrationProgress> progress,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var src = MigratorFactory.GetProvider(source.DbType);
        var dst = MigratorFactory.GetProvider(target.DbType);

        Report(progress, tableName, 0, $"Lendo índices de '{tableName}'...", LogLevel.Info);
        var indexes = (await src.GetIndexesAsync(source, tableName)).ToList();

        if (indexes.Count == 0)
        {
            Report(progress, tableName, 100, $"Nenhum índice em '{tableName}'.", LogLevel.Info);
            return;
        }

        Report(progress, tableName, 0, $"Criando {indexes.Count} índice(s) em '{tableName}'...", LogLevel.Info);
        await dst.CreateIndexesAsync(target, tableName, indexes, source.DbType);
        Report(progress, tableName, 100, $"Índices de '{tableName}' criados.", LogLevel.Success);
    }

    public async Task MigrateForeignKeysAsync(
        ConnectionConfig source,
        ConnectionConfig target,
        string tableName,
        IProgress<MigrationProgress> progress,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var src = MigratorFactory.GetProvider(source.DbType);
        var dst = MigratorFactory.GetProvider(target.DbType);

        Report(progress, tableName, 0, $"Lendo chaves estrangeiras de '{tableName}'...", LogLevel.Info);
        var fks = (await src.GetForeignKeysAsync(source, tableName)).ToList();

        if (fks.Count == 0)
        {
            Report(progress, tableName, 100, $"Nenhuma FK em '{tableName}'.", LogLevel.Info);
            return;
        }

        Report(progress, tableName, 0, $"Criando {fks.Count} FK(s) em '{tableName}'...", LogLevel.Info);
        await dst.CreateForeignKeysAsync(target, tableName, fks);
        Report(progress, tableName, 100, $"FKs de '{tableName}' criadas.", LogLevel.Success);
    }

    private static void Report(
        IProgress<MigrationProgress> progress,
        string table,
        double pct,
        string message,
        LogLevel level,
        long processedRows = 0,
        long totalRows = 0)
    {
        progress.Report(new MigrationProgress
        {
            CurrentTable  = table,
            Percentage    = pct,
            Message       = message,
            Level         = level,
            ProcessedRows = processedRows,
            TotalRows     = totalRows
        });
    }
}
