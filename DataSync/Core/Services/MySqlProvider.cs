using System.Data;
using System.Runtime.CompilerServices;
using System.Text;
using DataSync.Core.Models;
using MySqlConnector;
using ModelDbType = DataSync.Core.Models.DbType;

namespace DataSync.Core.Services;

internal sealed class MySqlProvider : IDatabaseProvider
{
    public async Task<bool> TestConnectionAsync(ConnectionConfig config)
    {
        try
        {
            await using var conn = new MySqlConnection(config.ToConnectionString());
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
        await using var conn = new MySqlConnection(config.ToServerConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"CREATE DATABASE IF NOT EXISTS `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci";
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<IEnumerable<TableInfo>> GetSchemaAsync(ConnectionConfig config)
    {
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT
                TABLE_NAME,
                COALESCE(TABLE_ROWS, 0),
                COALESCE(ROUND((DATA_LENGTH + INDEX_LENGTH) / 1024.0 / 1024.0, 2), 0)
            FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = @db AND TABLE_TYPE = 'BASE TABLE'
            ORDER BY TABLE_NAME";
        cmd.Parameters.AddWithValue("@db", config.Database);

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
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM `{tableName}`";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async Task<DataTable> GetTableSchemaAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        var schema = new DataTable();
        schema.Columns.Add("ColumnOrdinal", typeof(int));
        schema.Columns.Add("ColumnName",    typeof(string));
        schema.Columns.Add("DataTypeName",  typeof(string));
        schema.Columns.Add("AllowDBNull",   typeof(bool));

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT ORDINAL_POSITION, COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = @db AND TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION";
        cmd.Parameters.AddWithValue("@db",    config.Database);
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
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText   = $"SELECT * FROM `{tableName}`";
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
                var targetType = DbTypeMapper.MapColumnType(sourceType, sourceDbType, ModelDbType.MySQL);
                return $"  `{name}` {targetType} {(nullable ? "NULL" : "NOT NULL")}";
            });

        var sql = $"CREATE TABLE IF NOT EXISTS `{tableName}` (\n{string.Join(",\n", cols)}\n) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4";

        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task TruncateTableAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SET FOREIGN_KEY_CHECKS = 0";
        await cmd.ExecuteNonQueryAsync();
        cmd.CommandText = $"TRUNCATE TABLE `{tableName}`";
        await cmd.ExecuteNonQueryAsync();
        cmd.CommandText = "SET FOREIGN_KEY_CHECKS = 1";
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task BulkWriteAllAsync(
        ConnectionConfig config,
        string tableName,
        DataTable schema,
        IAsyncEnumerable<object?[][]> batches,
        CancellationToken ct)
    {
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync(ct);

        var colNames = schema.Rows.Cast<DataRow>()
            .OrderBy(r => (int)r["ColumnOrdinal"])
            .Select(r => $"`{(string)r["ColumnName"]}`")
            .ToArray();

        var quotedCols = string.Join(", ", colNames);

        const int chunkSize = 200;

        await foreach (var batch in batches.WithCancellation(ct))
        {
            for (int start = 0; start < batch.Length; start += chunkSize)
            {
                int len   = Math.Min(chunkSize, batch.Length - start);
                var chunk = batch[start..(start + len)];
                await ExecuteInsertChunkAsync(conn, tableName, quotedCols, colNames.Length, chunk, ct);
            }
        }
    }

    public async Task<IEnumerable<IndexInfo>> GetIndexesAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT INDEX_NAME, COLUMN_NAME, NOT NON_UNIQUE, INDEX_NAME = 'PRIMARY'
            FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = @db AND TABLE_NAME = @table
            ORDER BY INDEX_NAME, SEQ_IN_INDEX";
        cmd.Parameters.AddWithValue("@db",    config.Database);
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
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT k.CONSTRAINT_NAME, k.COLUMN_NAME,
                   k.REFERENCED_TABLE_NAME, k.REFERENCED_COLUMN_NAME,
                   r.UPDATE_RULE, r.DELETE_RULE
            FROM information_schema.KEY_COLUMN_USAGE k
            JOIN information_schema.REFERENTIAL_CONSTRAINTS r
                ON k.CONSTRAINT_NAME = r.CONSTRAINT_NAME
                AND k.CONSTRAINT_SCHEMA = r.CONSTRAINT_SCHEMA
            WHERE k.TABLE_SCHEMA = @db AND k.TABLE_NAME = @table
                AND k.REFERENCED_TABLE_NAME IS NOT NULL
            ORDER BY k.CONSTRAINT_NAME, k.ORDINAL_POSITION";
        cmd.Parameters.AddWithValue("@db",    config.Database);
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
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        foreach (var idx in indexes)
        {
            await using var cmd = conn.CreateCommand();
            var cols = string.Join(", ", idx.Columns.Select(c => $"`{c}`"));

            if (idx.IsPrimary)
            {
                cmd.CommandText = $"ALTER TABLE `{tableName}` ADD PRIMARY KEY ({cols})";
            }
            else
            {
                var unique = idx.IsUnique ? "UNIQUE " : "";
                cmd.CommandText = $"CREATE {unique}INDEX `{idx.Name}` ON `{tableName}` ({cols})";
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
        await using var conn = new MySqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        foreach (var fk in foreignKeys)
        {
            var cols    = string.Join(", ", fk.Columns.Select(c => $"`{c}`"));
            var refCols = string.Join(", ", fk.ReferencedColumns.Select(c => $"`{c}`"));

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
                ALTER TABLE `{tableName}`
                ADD CONSTRAINT `{fk.Name}`
                FOREIGN KEY ({cols})
                REFERENCES `{fk.ReferencedTable}` ({refCols})
                ON DELETE {fk.OnDelete}
                ON UPDATE {fk.OnUpdate}";

            try { await cmd.ExecuteNonQueryAsync(); }
            catch { /* ignora se a FK já existir */ }
        }
    }

    private static async Task ExecuteInsertChunkAsync(
        MySqlConnection conn,
        string tableName,
        string quotedCols,
        int colCount,
        object?[][] rows,
        CancellationToken ct)
    {
        var sb      = new StringBuilder();
        var @params = new List<MySqlParameter>(rows.Length * colCount);

        sb.Append($"INSERT IGNORE INTO `{tableName}` ({quotedCols}) VALUES ");

        for (int r = 0; r < rows.Length; r++)
        {
            if (r > 0) sb.Append(", ");
            sb.Append('(');
            for (int c = 0; c < colCount; c++)
            {
                if (c > 0) sb.Append(", ");
                var name = $"@p{r}_{c}";
                sb.Append(name);
                @params.Add(new MySqlParameter(name, rows[r][c] ?? DBNull.Value));
            }
            sb.Append(')');
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText    = sb.ToString();
        cmd.CommandTimeout = 0;
        cmd.Parameters.AddRange(@params.ToArray());
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
