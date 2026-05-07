using System.Data;
using System.Runtime.CompilerServices;
using DataSync.Core.Models;
using Microsoft.Data.SqlClient;
using ModelDbType = DataSync.Core.Models.DbType;

namespace DataSync.Core.Services;

internal sealed class SqlServerProvider : IDatabaseProvider
{
    public async Task<bool> TestConnectionAsync(ConnectionConfig config)
    {
        try
        {
            await using var conn = new SqlConnection(config.ToConnectionString());
            await conn.OpenAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task CreateDatabaseIfNotExistsAsync(ConnectionConfig config)
    {
        var dbName = config.Database;
        await using var conn = new SqlConnection(config.ToServerConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "IF NOT EXISTS (SELECT name FROM sys.databases WHERE name = @db) CREATE DATABASE [" + dbName + "]";
        cmd.Parameters.AddWithValue("@db", dbName);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<IEnumerable<TableInfo>> GetSchemaAsync(ConnectionConfig config)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT
                t.name,
                COALESCE(p.rows, 0),
                COALESCE(CAST(ROUND(SUM(a.total_pages) * 8.0 / 1024, 2) AS DECIMAL(10,2)), 0)
            FROM sys.tables t
            INNER JOIN sys.indexes i
                ON t.object_id = i.object_id AND i.type <= 1
            INNER JOIN sys.partitions p
                ON i.object_id = p.object_id AND i.index_id = p.index_id
            INNER JOIN sys.allocation_units a
                ON p.partition_id = a.container_id
            GROUP BY t.name, p.rows
            ORDER BY t.name";

        var tables = new List<TableInfo>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(new TableInfo
            {
                TableName     = reader.GetString(0),
                RowCount      = reader.GetInt64(1),
                EstimatedSize = $"{reader.GetDecimal(2):F2} MB"
            });
        }
        return tables;
    }

    public async Task<long> GetTableRowCountAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT_BIG(*) FROM [{tableName}]";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async Task<DataTable> GetTableSchemaAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        var schema = new DataTable();
        schema.Columns.Add("ColumnOrdinal", typeof(int));
        schema.Columns.Add("ColumnName",    typeof(string));
        schema.Columns.Add("DataTypeName",  typeof(string));
        schema.Columns.Add("AllowDBNull",   typeof(bool));

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT ORDINAL_POSITION, COLUMN_NAME, DATA_TYPE, IS_NULLABLE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION";
        cmd.Parameters.AddWithValue("@table", tableName);

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            schema.Rows.Add(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3) == "YES"
            );
        }
        return schema;
    }

    public async IAsyncEnumerable<object?[][]> ReadTableBatchesAsync(
        ConnectionConfig config,
        string tableName,
        int batchSize,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText    = $"SELECT * FROM [{tableName}]";
        cmd.CommandTimeout = 0;

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        int colCount = reader.FieldCount;
        var batch = new List<object?[]>(batchSize);

        while (await reader.ReadAsync(ct))
        {
            var row = new object?[colCount];
            for (int i = 0; i < colCount; i++)
                row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);

            batch.Add(row);

            if (batch.Count >= batchSize)
            {
                yield return batch.ToArray();
                batch.Clear();
            }
        }

        if (batch.Count > 0)
            yield return batch.ToArray();
    }

    public async Task CreateTableIfNotExistsAsync(
        ConnectionConfig config,
        string tableName,
        DataTable schema,
        ModelDbType sourceDbType)
    {
        var cols = schema.Rows.Cast<DataRow>()
            .OrderBy(r => (int)r["ColumnOrdinal"])
            .Select(r =>
            {
                var name       = (string)r["ColumnName"];
                var sourceType = (string)r["DataTypeName"];
                var nullable   = (bool)r["AllowDBNull"];
                var targetType = DbTypeMapper.MapColumnType(sourceType, sourceDbType, ModelDbType.SQLServer);
                return $"  [{name}] {targetType} {(nullable ? "NULL" : "NOT NULL")}";
            });

        var sql = $@"
            IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = '{tableName}')
            CREATE TABLE [{tableName}] (
            {string.Join(",\n", cols)}
            )";

        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task TruncateTableAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DELETE FROM [{tableName}]";
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task BulkWriteAllAsync(
        ConnectionConfig config,
        string tableName,
        DataTable schema,
        IAsyncEnumerable<object?[][]> batches,
        CancellationToken ct)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync(ct);

        var colNames = schema.Rows.Cast<DataRow>()
            .OrderBy(r => (int)r["ColumnOrdinal"])
            .Select(r => (string)r["ColumnName"])
            .ToArray();

        var dt = new DataTable();
        foreach (var col in colNames) dt.Columns.Add(col);

        using var bulk = new SqlBulkCopy(conn)
        {
            DestinationTableName = $"[{tableName}]",
            BulkCopyTimeout      = 0,
            BatchSize            = 5000
        };

        await foreach (var batch in batches.WithCancellation(ct))
        {
            dt.Rows.Clear();
            foreach (var row in batch) dt.Rows.Add(row);
            await bulk.WriteToServerAsync(dt, ct);
        }
    }

    public async Task<IEnumerable<IndexInfo>> GetIndexesAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT i.name, c.name, i.is_unique, i.is_primary_key
            FROM sys.indexes i
            JOIN sys.index_columns ic
                ON i.object_id = ic.object_id AND i.index_id = ic.index_id
            JOIN sys.columns c
                ON ic.object_id = c.object_id AND ic.column_id = c.column_id
            JOIN sys.tables t ON i.object_id = t.object_id
            WHERE t.name = @table AND i.name IS NOT NULL AND i.type > 0
            ORDER BY i.name, ic.key_ordinal";
        cmd.Parameters.AddWithValue("@table", tableName);

        var groups = new Dictionary<string, IndexInfo>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var name      = reader.GetString(0);
            var column    = reader.GetString(1);
            var isUnique  = reader.GetBoolean(2);
            var isPrimary = reader.GetBoolean(3);

            if (!groups.TryGetValue(name, out var info))
            {
                info = new IndexInfo { Name = name, IsUnique = isUnique, IsPrimary = isPrimary };
                groups[name] = info;
            }
            info.Columns = [..info.Columns, column];
        }
        return groups.Values;
    }

    public async Task<IEnumerable<ForeignKeyInfo>> GetForeignKeysAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT fk.name, c.name, rt.name, rc.name,
                   LOWER(fk.update_referential_action_desc),
                   LOWER(fk.delete_referential_action_desc)
            FROM sys.foreign_keys fk
            JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
            JOIN sys.columns c
                ON fkc.parent_object_id = c.object_id AND fkc.parent_column_id = c.column_id
            JOIN sys.tables t ON fk.parent_object_id = t.object_id
            JOIN sys.tables rt ON fk.referenced_object_id = rt.object_id
            JOIN sys.columns rc
                ON fkc.referenced_object_id = rc.object_id AND fkc.referenced_column_id = rc.column_id
            WHERE t.name = @table
            ORDER BY fk.name, fkc.constraint_column_id";
        cmd.Parameters.AddWithValue("@table", tableName);

        var groups = new Dictionary<string, ForeignKeyInfo>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var name     = reader.GetString(0);
            var col      = reader.GetString(1);
            var refTable = reader.GetString(2);
            var refCol   = reader.GetString(3);
            var updRule  = reader.GetString(4);
            var delRule  = reader.GetString(5);

            if (!groups.TryGetValue(name, out var fk))
            {
                fk = new ForeignKeyInfo
                {
                    Name            = name,
                    ReferencedTable = refTable,
                    OnUpdate        = DbTypeMapper.NormalizeReferentialAction(updRule),
                    OnDelete        = DbTypeMapper.NormalizeReferentialAction(delRule)
                };
                groups[name] = fk;
            }
            fk.Columns           = [..fk.Columns, col];
            fk.ReferencedColumns = [..fk.ReferencedColumns, refCol];
        }
        return groups.Values;
    }

    public async Task CreateIndexesAsync(
        ConnectionConfig config,
        string tableName,
        IEnumerable<IndexInfo> indexes,
        ModelDbType sourceDbType)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        foreach (var idx in indexes)
        {
            await using var cmd = conn.CreateCommand();
            var cols = string.Join(", ", idx.Columns.Select(c => $"[{c}]"));

            if (idx.IsPrimary)
            {
                cmd.CommandText = $"ALTER TABLE [{tableName}] ADD CONSTRAINT [PK_{tableName}] PRIMARY KEY ({cols})";
            }
            else
            {
                var unique = idx.IsUnique ? "UNIQUE " : "";
                cmd.CommandText = $"CREATE {unique}INDEX [{idx.Name}] ON [{tableName}] ({cols})";
            }

            try { await cmd.ExecuteNonQueryAsync(); }
            catch { /* ignora se o índice já existir */ }
        }
    }

    public async Task CreateForeignKeysAsync(
        ConnectionConfig config,
        string tableName,
        IEnumerable<ForeignKeyInfo> foreignKeys)
    {
        await using var conn = new SqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        foreach (var fk in foreignKeys)
        {
            var cols    = string.Join(", ", fk.Columns.Select(c => $"[{c}]"));
            var refCols = string.Join(", ", fk.ReferencedColumns.Select(c => $"[{c}]"));

            // SQL Server não suporta RESTRICT — mapeia para NO ACTION
            var onDelete = fk.OnDelete == "RESTRICT" ? "NO ACTION" : fk.OnDelete;
            var onUpdate = fk.OnUpdate == "RESTRICT" ? "NO ACTION" : fk.OnUpdate;

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
                ALTER TABLE [{tableName}]
                ADD CONSTRAINT [{fk.Name}]
                FOREIGN KEY ({cols})
                REFERENCES [{fk.ReferencedTable}] ({refCols})
                ON DELETE {onDelete}
                ON UPDATE {onUpdate}";

            try { await cmd.ExecuteNonQueryAsync(); }
            catch { /* ignora se a FK já existir */ }
        }
    }
}
