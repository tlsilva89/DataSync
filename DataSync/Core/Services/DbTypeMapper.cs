using DataSync.Core.Models;

namespace DataSync.Core.Services;

internal static class DbTypeMapper
{
    public static string MapColumnType(string sourceType, DbType sourceDb, DbType targetDb)
    {
        var (baseType, precision) = ParseType(sourceType);
        var normalized = NormalizeType(baseType);
        return GetTargetType(normalized, precision, targetDb);
    }

    private static (string Base, string? Precision) ParseType(string sourceType)
    {
        var open  = sourceType.IndexOf('(');
        var close = sourceType.LastIndexOf(')');
        if (open < 0 || close <= open)
            return (sourceType.Trim(), null);

        return (
            sourceType[..open].Trim(),
            sourceType[(open + 1)..close].Trim()
        );
    }

    private static string NormalizeType(string baseType)
    {
        return baseType.ToLowerInvariant().Replace(" unsigned", "") switch
        {
            "int" or "integer" or "int4" or "int32" or "mediumint" => "int",
            "bigint" or "int8" or "int64"                          => "bigint",
            "smallint" or "int2" or "int16"                        => "smallint",
            "tinyint"                                              => "tinyint",
            "varchar" or "character varying" or "nvarchar"         => "varchar",
            "char" or "character" or "nchar" or "bpchar"           => "char",
            "text" or "longtext" or "mediumtext" or "tinytext" or "clob" => "text",
            "decimal" or "numeric" or "money" or "smallmoney"      => "decimal",
            "float" or "float4" or "real"                          => "float",
            "double" or "float8" or "double precision"             => "double",
            "datetime" or "timestamp" or "timestamp without time zone"
                or "timestamp with time zone" or "datetime2" or "datetimeoffset" => "datetime",
            "date"                                     => "date",
            "time" or "time without time zone"         => "time",
            "boolean" or "bool" or "bit"               => "boolean",
            "blob" or "bytea" or "varbinary" or "image" or "binary"
                or "longblob" or "mediumblob" or "tinyblob"        => "blob",
            "json" or "jsonb"                          => "json",
            "uuid" or "uniqueidentifier"               => "uuid",
            _                                          => "text"
        };
    }

    private static string GetTargetType(string normalized, string? precision, DbType targetDb) =>
        targetDb switch
        {
            DbType.MySQL => normalized switch
            {
                "int"      => "INT",
                "bigint"   => "BIGINT",
                "smallint" => "SMALLINT",
                "tinyint"  => "TINYINT",
                "varchar"  => precision is not null ? $"VARCHAR({precision})" : "VARCHAR(255)",
                "char"     => precision is not null ? $"CHAR({precision})"    : "CHAR(1)",
                "text"     => "LONGTEXT",
                "decimal"  => precision is not null ? $"DECIMAL({precision})" : "DECIMAL(18,6)",
                "float"    => "FLOAT",
                "double"   => "DOUBLE",
                "datetime" => "DATETIME",
                "date"     => "DATE",
                "time"     => "TIME",
                "boolean"  => "TINYINT(1)",
                "blob"     => "LONGBLOB",
                "json"     => "JSON",
                "uuid"     => "VARCHAR(36)",
                _          => "LONGTEXT"
            },
            DbType.PostgreSQL => normalized switch
            {
                "int"      => "INTEGER",
                "bigint"   => "BIGINT",
                "smallint" => "SMALLINT",
                "tinyint"  => "SMALLINT",
                "varchar"  => precision is not null ? $"VARCHAR({precision})" : "VARCHAR(255)",
                "char"     => precision is not null ? $"CHAR({precision})"    : "CHAR(1)",
                "text"     => "TEXT",
                "decimal"  => precision is not null ? $"NUMERIC({precision})" : "NUMERIC(18,6)",
                "float"    => "REAL",
                "double"   => "DOUBLE PRECISION",
                "datetime" => "TIMESTAMP",
                "date"     => "DATE",
                "time"     => "TIME",
                "boolean"  => "BOOLEAN",
                "blob"     => "BYTEA",
                "json"     => "JSONB",
                "uuid"     => "UUID",
                _          => "TEXT"
            },
            DbType.SQLServer => normalized switch
            {
                "int"      => "INT",
                "bigint"   => "BIGINT",
                "smallint" => "SMALLINT",
                "tinyint"  => "TINYINT",
                "varchar"  => precision is not null ? $"NVARCHAR({precision})" : "NVARCHAR(255)",
                "char"     => precision is not null ? $"NCHAR({precision})"    : "NCHAR(1)",
                "text"     => "NVARCHAR(MAX)",
                "decimal"  => precision is not null ? $"DECIMAL({precision})"  : "DECIMAL(18,6)",
                "float"    => "REAL",
                "double"   => "FLOAT",
                "datetime" => "DATETIME2",
                "date"     => "DATE",
                "time"     => "TIME",
                "boolean"  => "BIT",
                "blob"     => "VARBINARY(MAX)",
                "json"     => "NVARCHAR(MAX)",
                "uuid"     => "UNIQUEIDENTIFIER",
                _          => "NVARCHAR(MAX)"
            },
            _ => throw new NotSupportedException()
        };

    public static string QuoteIdentifier(string name, DbType dbType) => dbType switch
    {
        DbType.MySQL      => $"`{name}`",
        DbType.PostgreSQL => $"\"{name}\"",
        DbType.SQLServer  => $"[{name}]",
        _                 => name
    };

    public static string NormalizeReferentialAction(string action) =>
        action.ToUpperInvariant().Replace("_", " ") switch
        {
            "CASCADE"     => "CASCADE",
            "SET NULL"    => "SET NULL",
            "SET DEFAULT" => "SET DEFAULT",
            "RESTRICT"    => "RESTRICT",
            _             => "NO ACTION"
        };
}
