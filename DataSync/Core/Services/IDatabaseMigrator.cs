using DataSync.Core.Models;

namespace DataSync.Core.Services;

public interface IDatabaseMigrator
{
    Task<bool> TestConnectionAsync(ConnectionConfig config);
    Task<IEnumerable<TableInfo>> GetSchemaAsync(ConnectionConfig config);
    Task MigrateTableAsync(
        ConnectionConfig source,
        ConnectionConfig target,
        string tableName,
        IProgress<MigrationProgress> progressReporter,
        MigrationMode mode = MigrationMode.InsertNew,
        CancellationToken cancellationToken = default);
    Task MigrateIndexesAsync(
        ConnectionConfig source,
        ConnectionConfig target,
        string tableName,
        IProgress<MigrationProgress> progressReporter,
        CancellationToken cancellationToken = default);
    Task MigrateForeignKeysAsync(
        ConnectionConfig source,
        ConnectionConfig target,
        string tableName,
        IProgress<MigrationProgress> progressReporter,
        CancellationToken cancellationToken = default);
}
