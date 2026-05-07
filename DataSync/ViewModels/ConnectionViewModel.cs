using CommunityToolkit.Mvvm.ComponentModel;
using DataSync.Core.Models;

namespace DataSync.ViewModels;

public partial class ConnectionViewModel : ViewModelBase
{
    public static string[] DbTypeNames { get; } = ["MySQL", "PostgreSQL", "SQL Server"];

    public bool DatabaseRequired { get; init; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Port))]
    private int _dbTypeIndex = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private string _server = "localhost";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private int _port = 3306;

    [ObservableProperty] private string _user     = "";
    [ObservableProperty] private string _password = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private string _database = "";

    [ObservableProperty]
    private string _schema = "public";

    public bool IsPostgreSQL => DbTypeIndex == 1;

    partial void OnDbTypeIndexChanged(int value)
    {
        Port = value switch
        {
            0 => 3306,
            1 => 5432,
            2 => 1433,
            _ => 3306
        };
        OnPropertyChanged(nameof(IsPostgreSQL));
    }

    public ConnectionConfig ToConfig() => new()
    {
        DbType   = (DbType)DbTypeIndex,
        Server   = Server,
        Port     = Port,
        User     = User,
        Password = Password,
        Database = Database,
        Schema   = IsPostgreSQL ? (string.IsNullOrWhiteSpace(Schema) ? "public" : Schema) : "public"
    };

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(Server) &&
        (!DatabaseRequired || !string.IsNullOrWhiteSpace(Database)) &&
        Port > 0;
}
