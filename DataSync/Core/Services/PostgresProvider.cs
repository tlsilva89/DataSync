using System.Data;
using System.Runtime.CompilerServices;
using DataSync.Core.Models;
using Npgsql;
using ModelDbType = DataSync.Core.Models.DbType;

namespace DataSync.Core.Services;

internal sealed class PostgresProvider : IDatabaseProvider
{
    public async Task<bool> TestConnectionAsync(ConnectionConfig config)
    {
        try
        {
            await using var conn = new NpgsqlConnection(config.ToConnectionString());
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
        await using var conn = new NpgsqlConnection(config.ToServerConnectionString());
        await conn.OpenAsync();

        await using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT 1 FROM pg_database WHERE datname = @db";
        checkCmd.Parameters.AddWithValue("db", dbName);
        var exists = await checkCmd.ExecuteScalarAsync();

        if (exists is null)
        {
            await using var createCmd = conn.CreateCommand();
            createCmd.CommandText = $"CREATE DATABASE \"{dbName}\" ENCODING 'UTF8'";
            await createCmd.ExecuteNonQueryAsync();
        }
    }

    public async Task<IEnumerable<TableInfo>> GetSchemaAsync(ConnectionConfig config)
    {
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT
                t.table_name,
                COALESCE(s.n_live_tup, 0),
                COALESCE(ROUND(pg_total_relation_size(quote_ident(t.table_name))::numeric / 1024 / 1024, 2), 0)
            FROM information_schema.tables t
            LEFT JOIN pg_stat_user_tables s ON s.relname = t.table_name
            WHERE t.table_schema = @schema AND t.table_type = 'BASE TABLE'
            ORDER BY t.table_name";
        cmd.Parameters.AddWithValue("schema", config.Schema);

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
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM \"{config.Schema}\".\"{tableName}\"";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async Task<DataTable> GetTableSchemaAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        var schema = new DataTable();
        schema.Columns.Add("ColumnOrdinal", typeof(int));
        schema.Columns.Add("ColumnName",    typeof(string));
        schema.Columns.Add("DataTypeName",  typeof(string));
        schema.Columns.Add("AllowDBNull",   typeof(bool));

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT ordinal_position, column_name, udt_name, is_nullable
            FROM information_schema.columns
            WHERE table_schema = @schema AND table_name = @table
            ORDER BY ordinal_position";
        cmd.Parameters.AddWithValue("schema", config.Schema);
        cmd.Parameters.AddWithValue("table",  tableName);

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
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText    = $"SELECT * FROM \"{config.Schema}\".\"{tableName}\"";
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
                var targetType = DbTypeMapper.MapColumnType(sourceType, sourceDbType, ModelDbType.PostgreSQL);
                return $"  \"{name}\" {targetType} {(nullable ? "NULL" : "NOT NULL")}";
            });

        var sql = $"CREATE TABLE IF NOT EXISTS \"{config.Schema}\".\"{tableName}\" (\n{string.Join(",\n", cols)}\n)";

        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task TruncateTableAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"TRUNCATE TABLE \"{config.Schema}\".\"{tableName}\" CASCADE";
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task BulkWriteAllAsync(
        ConnectionConfig config,
        string tableName,
        DataTable schema,
        IAsyncEnumerable<object?[][]> batches,
        CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync(ct);

        var colNames = schema.Rows.Cast<DataRow>()
            .OrderBy(r => (int)r["ColumnOrdinal"])
            .Select(r => $"\"{(string)r["ColumnName"]}\"")
            .ToArray();

        var copyCmd = $"COPY \"{config.Schema}\".\"{tableName}\" ({string.Join(",", colNames)}) FROM STDIN (FORMAT BINARY)";
        await using var importer = await conn.BeginBinaryImportAsync(copyCmd, ct);

        await foreach (var batch in batches.WithCancellation(ct))
        {
            foreach (var row in batch)
            {
                await importer.StartRowAsync(ct);
                foreach (var value in row)
                {
                    if (value is null or DBNull)
                        await importer.WriteNullAsync(ct);
                    else
                        await importer.WriteAsync(value, NpgsqlTypes.NpgsqlDbType.Unknown, ct);
                }
            }
        }

        await importer.CompleteAsync(ct);
    }

    public async Task<IEnumerable<IndexInfo>> GetIndexesAsync(ConnectionConfig config, string tableName)
    {
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT i.relname, a.attname, ix.indisunique, ix.indisprimary
            FROM pg_class t
            JOIN pg_namespace ns ON ns.oid = t.relnamespace
            JOIN pg_index ix ON t.oid = ix.indrelid
            JOIN pg_class i ON i.oid = ix.indexrelid
            JOIN unnest(ix.indkey) WITH ORDINALITY AS u(attnum, ord) ON true
            JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = u.attnum
            WHERE t.relname = @table AND t.relkind = 'r' AND ns.nspname = @schema
            ORDER BY i.relname, u.ord";
        cmd.Parameters.AddWithValue("table",  tableName);
        cmd.Parameters.AddWithValue("schema", config.Schema);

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
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT tc.constraint_name, kcu.column_name,
                   ccu.table_name, ccu.column_name,
                   rc.update_rule, rc.delete_rule
            FROM information_schema.table_constraints tc
            JOIN information_schema.key_column_usage kcu
                ON tc.constraint_name = kcu.constraint_name AND tc.table_schema = kcu.table_schema
            JOIN information_schema.constraint_column_usage ccu
                ON ccu.constraint_name = tc.constraint_name AND ccu.table_schema = tc.table_schema
            JOIN information_schema.referential_constraints rc
                ON rc.constraint_name = tc.constraint_name AND rc.constraint_schema = tc.table_schema
            WHERE tc.constraint_type = 'FOREIGN KEY'
                AND tc.table_name = @table
                AND tc.table_schema = @schema
            ORDER BY tc.constraint_name, kcu.ordinal_position";
        cmd.Parameters.AddWithValue("table",  tableName);
        cmd.Parameters.AddWithValue("schema", config.Schema);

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
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        foreach (var idx in indexes)
        {
            await using var cmd = conn.CreateCommand();
            var cols = string.Join(", ", idx.Columns.Select(c => $"\"{c}\""));

            if (idx.IsPrimary)
            {
                cmd.CommandText = $"ALTER TABLE \"{config.Schema}\".\"{tableName}\" ADD PRIMARY KEY ({cols})";
            }
            else
            {
                var unique = idx.IsUnique ? "UNIQUE " : "";
                cmd.CommandText = $"CREATE {unique}INDEX \"{idx.Name}\" ON \"{config.Schema}\".\"{tableName}\" ({cols})";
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
        await using var conn = new NpgsqlConnection(config.ToConnectionString());
        await conn.OpenAsync();

        foreach (var fk in foreignKeys)
        {
            var cols    = string.Join(", ", fk.Columns.Select(c => $"\"{c}\""));
            var refCols = string.Join(", ", fk.ReferencedColumns.Select(c => $"\"{c}\""));

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
                ALTER TABLE ""{config.Schema}"".""{tableName}""
                ADD CONSTRAINT ""{fk.Name}""
                FOREIGN KEY ({cols})
                REFERENCES ""{config.Schema}"".""{fk.ReferencedTable}"" ({refCols})
                ON DELETE {fk.OnDelete}
                ON UPDATE {fk.OnUpdate}";

            try { await cmd.ExecuteNonQueryAsync(); }
            catch { /* ignora se a FK já existir */ }
        }
    }
}
