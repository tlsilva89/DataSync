using DataSync.Core.Models;

namespace DataSync.Core.Services;

internal static class MigratorFactory
{
    private static readonly MySqlProvider MySql = new();
    private static readonly PostgresProvider Postgres = new();
    private static readonly SqlServerProvider SqlServer = new();

    public static IDatabaseProvider GetProvider(DbType dbType) => dbType switch
    {
        DbType.MySQL      => MySql,
        DbType.PostgreSQL => Postgres,
        DbType.SQLServer  => SqlServer,
        _ => throw new NotSupportedException($"DbType {dbType} não suportado.")
    };
}
