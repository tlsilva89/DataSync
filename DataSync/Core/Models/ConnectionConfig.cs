namespace DataSync.Core.Models;

public enum DbType { MySQL = 0, PostgreSQL = 1, SQLServer = 2 }

public class ConnectionConfig
{
    public DbType DbType { get; set; } = DbType.MySQL;
    public string Server { get; set; } = "localhost";
    public int Port { get; set; } = 3306;
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string Database { get; set; } = "";
    public string Schema { get; set; } = "public";

    public string ToConnectionString() => string.IsNullOrWhiteSpace(Database)
        ? ToServerConnectionString()
        : DbType switch
        {
            DbType.MySQL =>
                $"Server={Server};Port={Port};User ID={User};Password={Password};Database={Database};AllowLoadLocalInfile=true;",
            DbType.PostgreSQL =>
                $"Host={Server};Port={Port};Username={User};Password={Password};Database={Database};",
            DbType.SQLServer =>
                $"Server={Server},{Port};User Id={User};Password={Password};Database={Database};TrustServerCertificate=True;",
            _ => throw new NotSupportedException($"DbType {DbType} não suportado.")
        };

    public string ToServerConnectionString() => DbType switch
    {
        DbType.MySQL =>
            $"Server={Server};Port={Port};User ID={User};Password={Password};AllowLoadLocalInfile=true;",
        DbType.PostgreSQL =>
            $"Host={Server};Port={Port};Username={User};Password={Password};Database=postgres;",
        DbType.SQLServer =>
            $"Server={Server},{Port};User Id={User};Password={Password};TrustServerCertificate=True;",
        _ => throw new NotSupportedException($"DbType {DbType} não suportado.")
    };
}
