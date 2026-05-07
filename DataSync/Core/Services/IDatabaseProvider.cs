using System.Data;
using DataSync.Core.Models;
using ModelDbType = DataSync.Core.Models.DbType;

namespace DataSync.Core.Services;

internal interface IDatabaseProvider
{
    Task<bool> TestConnectionAsync(ConnectionConfig config);
    Task CreateDatabaseIfNotExistsAsync(ConnectionConfig config);
    Task<IEnumerable<TableInfo>> GetSchemaAsync(ConnectionConfig config);
    Task<long> GetTableRowCountAsync(ConnectionConfig config, string tableName);
    Task<DataTable> GetTableSchemaAsync(ConnectionConfig config, string tableName);
    IAsyncEnumerable<object?[][]> ReadTableBatchesAsync(
        ConnectionConfig config,
        string tableName,
        int batchSize,
        CancellationToken ct);
    Task CreateTableIfNotExistsAsync(
        ConnectionConfig config,
        string tableName,
        DataTable schema,
        ModelDbType sourceDbType);
    Task TruncateTableAsync(ConnectionConfig config, string tableName);
    Task BulkWriteAllAsync(
        ConnectionConfig config,
        string tableName,
        DataTable schema,
        IAsyncEnumerable<object?[][]> batches,
        CancellationToken ct);
    Task<IEnumerable<IndexInfo>> GetIndexesAsync(ConnectionConfig config, string tableName);
    Task<IEnumerable<ForeignKeyInfo>> GetForeignKeysAsync(ConnectionConfig config, string tableName);
    Task CreateIndexesAsync(
        ConnectionConfig config,
        string tableName,
        IEnumerable<IndexInfo> indexes,
        ModelDbType sourceDbType);
    Task CreateForeignKeysAsync(
        ConnectionConfig config,
        string tableName,
        IEnumerable<ForeignKeyInfo> foreignKeys);
}
