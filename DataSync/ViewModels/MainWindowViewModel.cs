using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataSync.Core.Models;
using DataSync.Core.Services;

namespace DataSync.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly MigrationEngine _engine = new();
    private CancellationTokenSource? _migrationCts;

    // ── Step navigation ────────────────────────────────────────────────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsStep1), nameof(IsStep2), nameof(IsStep3),
        nameof(Step1Bg), nameof(Step2Bg), nameof(Step3Bg),
        nameof(Step1Fg), nameof(Step2Fg), nameof(Step3Fg),
        nameof(Step1LabelFg), nameof(Step2LabelFg), nameof(Step3LabelFg))]
    private int _currentStep = 0;

    public bool IsStep1 => CurrentStep == 0;
    public bool IsStep2 => CurrentStep == 1;
    public bool IsStep3 => CurrentStep == 2;

    // Step indicator brushes
    private static readonly SolidColorBrush BrushActive   = new(Color.Parse("#10b981"));
    private static readonly SolidColorBrush BrushDone     = new(Color.Parse("#065f46"));
    private static readonly SolidColorBrush BrushInactive = new(Color.Parse("#1e293b"));
    private static readonly SolidColorBrush BrushWhite    = new(Colors.White);
    private static readonly SolidColorBrush BrushMuted    = new(Color.Parse("#64748b"));

    public IBrush Step1Bg => CurrentStep == 0 ? BrushActive : BrushDone;
    public IBrush Step2Bg => CurrentStep == 1 ? BrushActive : (CurrentStep > 1 ? BrushDone : BrushInactive);
    public IBrush Step3Bg => CurrentStep == 2 ? BrushActive : BrushInactive;

    public IBrush Step1Fg      => BrushWhite;
    public IBrush Step2Fg      => CurrentStep >= 1 ? BrushWhite : BrushMuted;
    public IBrush Step3Fg      => CurrentStep >= 2 ? BrushWhite : BrushMuted;
    public IBrush Step1LabelFg => BrushWhite;
    public IBrush Step2LabelFg => CurrentStep >= 1 ? BrushWhite : BrushMuted;
    public IBrush Step3LabelFg => CurrentStep >= 2 ? BrushWhite : BrushMuted;

    // ── Step 1: Connection ─────────────────────────────────────────────────
    public ConnectionViewModel Source { get; } = new();
    public ConnectionViewModel Target { get; } = new() { DbTypeIndex = 1, DatabaseRequired = false };

    public MainWindowViewModel()
    {
        Source.PropertyChanged += (_, _) => TestConnectionCommand.NotifyCanExecuteChanged();
        Target.PropertyChanged += (_, _) => TestConnectionCommand.NotifyCanExecuteChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusBackground), nameof(StatusForeground))]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    private bool _isBusy = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusVisible))]
    private string _connectionStatus = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusBackground), nameof(StatusForeground))]
    private bool _isConnectionError = false;

    public bool StatusVisible => !string.IsNullOrEmpty(ConnectionStatus);

    public IBrush StatusBackground => IsConnectionError
        ? new SolidColorBrush(Color.Parse("#2d0a0a"))
        : new SolidColorBrush(Color.Parse("#022c22"));

    public IBrush StatusForeground => IsConnectionError
        ? new SolidColorBrush(Color.Parse("#ef4444"))
        : new SolidColorBrush(Color.Parse("#6ee7b7"));

    [RelayCommand(CanExecute = nameof(CanTestConnection))]
    private async Task TestConnectionAsync()
    {
        IsBusy           = true;
        ConnectionStatus = "Testando conexões...";
        IsConnectionError = false;

        try
        {
            var srcOk = await _engine.TestConnectionAsync(Source.ToConfig());
            if (!srcOk)
            {
                ConnectionStatus  = "Falha na conexão de ORIGEM. Verifique as credenciais.";
                IsConnectionError = true;
                return;
            }

            var dstFull = Target.ToConfig();
            var dstServer = new ConnectionConfig
            {
                DbType = dstFull.DbType, Server = dstFull.Server,
                Port   = dstFull.Port,   User   = dstFull.User,
                Password = dstFull.Password
            };
            var dstOk = await _engine.TestConnectionAsync(dstServer);
            if (!dstOk)
            {
                ConnectionStatus  = "Falha na conexão de DESTINO. Verifique as credenciais.";
                IsConnectionError = true;
                return;
            }

            ConnectionStatus = "Conexões OK. Carregando schema...";

            var tables = (await _engine.GetSchemaAsync(Source.ToConfig())).ToList();

            Tables.Clear();
            foreach (var t in tables)
            {
                t.PropertyChanged += OnTableSelectionChanged;
                Tables.Add(t);
            }
            SelectedCount = Tables.Count(t => t.IsSelected);

            CurrentStep = 1;
        }
        catch (Exception ex)
        {
            ConnectionStatus  = $"Erro: {ex.Message}";
            IsConnectionError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanTestConnection() => !IsBusy && Source.IsValid && Target.IsValid;

    // ── Step 2: Schema discovery ───────────────────────────────────────────
    public ObservableCollection<TableInfo> Tables { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTables), nameof(SelectionSummary))]
    [NotifyCanExecuteChangedFor(nameof(StartMigrationCommand))]
    private int _selectedCount = 0;

    public bool HasSelectedTables => SelectedCount > 0;

    public string SelectionSummary =>
        SelectedCount == 0
            ? "Nenhuma tabela selecionada"
            : $"{SelectedCount} de {Tables.Count} tabelas selecionadas";

    public static string[] MigrationModeNames { get; } =
        ["Inserir novos (preservar existentes)", "Truncar e reinserir tudo"];

    [ObservableProperty]
    private int _migrationModeIndex = 0;

    public MigrationMode SelectedMigrationMode => (MigrationMode)MigrationModeIndex;

    [ObservableProperty]
    private bool _migrateIndexes = true;

    private void OnTableSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TableInfo.IsSelected)) return;
        SelectedCount = Tables.Count(t => t.IsSelected);
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var t in Tables) t.IsSelected = true;
    }

    [RelayCommand]
    private void DeselectAll()
    {
        foreach (var t in Tables) t.IsSelected = false;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTables))]
    private void StartMigration()
    {
        Logs.Clear();
        TotalProgress    = 0;
        TableProgress    = 0;
        CurrentTableName = "";
        ProgressStats    = "";
        MigrationDone    = false;
        CurrentStep      = 2;
        _ = RunMigrationAsync();
    }

    [RelayCommand]
    private void GoBack() => CurrentStep = Math.Max(0, CurrentStep - 1);

    // ── Step 3: Migration & progress ───────────────────────────────────────
    [ObservableProperty] private double _totalProgress    = 0;
    [ObservableProperty] private double _tableProgress    = 0;
    [ObservableProperty] private string _currentTableName = "";
    [ObservableProperty] private string _progressStats    = "";
    [ObservableProperty] private bool   _migrationDone    = false;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelMigrationCommand))]
    private bool _isMigrating = false;

    public ObservableCollection<LogEntry> Logs { get; } = [];

    [RelayCommand(CanExecute = nameof(IsMigrating))]
    private void CancelMigration()
    {
        _migrationCts?.Cancel();
        AddLog("Cancelamento solicitado...", LogLevel.Warning);
    }

    private async Task RunMigrationAsync()
    {
        _migrationCts = new CancellationTokenSource();
        var ct = _migrationCts.Token;

        IsMigrating = true;

        var selected = Tables.Where(t => t.IsSelected).ToList();
        int total    = selected.Count;
        int done     = 0;

        AddLog($"Iniciando migração de {total} tabela(s)...", LogLevel.Info);

        var src  = Source.ToConfig();
        var dst  = Target.ToConfig();
        var mode = SelectedMigrationMode;

        if (string.IsNullOrWhiteSpace(dst.Database))
        {
            dst.Database = src.Database;
            AddLog($"Banco de destino não informado, usando '{dst.Database}'.", LogLevel.Info);
        }

        try
        {
            await _engine.CreateDatabaseIfNotExistsAsync(dst);
            AddLog($"Banco '{dst.Database}' verificado/criado no destino.", LogLevel.Info);
        }
        catch (Exception ex)
        {
            AddLog($"Aviso ao verificar banco de destino: {ex.Message}", LogLevel.Warning);
        }

        // ── Fase 1: dados ──────────────────────────────────────────────────
        foreach (var table in selected)
        {
            if (ct.IsCancellationRequested) break;

            CurrentTableName = table.TableName;
            TableProgress    = 0;
            ProgressStats    = $"Tabela {done + 1} de {total}";

            AddLog($"Migrando '{table.TableName}'...", LogLevel.Info);

            try
            {
                var progress = new Progress<MigrationProgress>(p =>
                {
                    if (p.Percentage > 0) TableProgress = p.Percentage;
                    if (!string.IsNullOrEmpty(p.Message))
                        AddLog(p.Message, p.Level);
                });

                await _engine.MigrateTableAsync(src, dst, table.TableName, progress, mode, ct);
                await Task.Yield();
                done++;
                TotalProgress = (double)done / total * 100;
            }
            catch (OperationCanceledException)
            {
                AddLog($"Migração cancelada em '{table.TableName}'.", LogLevel.Warning);
                break;
            }
            catch (Exception ex)
            {
                AddLog($"ERRO em '{table.TableName}': {ex.Message}", LogLevel.Error);
            }
        }

        // ── Fase 2: índices e FKs ─────────────────────────────────────────
        if (MigrateIndexes && !ct.IsCancellationRequested)
        {
            AddLog("Migrando índices e chaves primárias...", LogLevel.Info);
            foreach (var table in selected)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    var progress = new Progress<MigrationProgress>(p =>
                    {
                        if (!string.IsNullOrEmpty(p.Message))
                            AddLog(p.Message, p.Level);
                    });
                    await _engine.MigrateIndexesAsync(src, dst, table.TableName, progress, ct);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    AddLog($"ERRO nos índices de '{table.TableName}': {ex.Message}", LogLevel.Error);
                }
            }

            if (!ct.IsCancellationRequested)
            {
                AddLog("Migrando chaves estrangeiras...", LogLevel.Info);
                foreach (var table in selected)
                {
                    if (ct.IsCancellationRequested) break;
                    try
                    {
                        var progress = new Progress<MigrationProgress>(p =>
                        {
                            if (!string.IsNullOrEmpty(p.Message))
                                AddLog(p.Message, p.Level);
                        });
                        await _engine.MigrateForeignKeysAsync(src, dst, table.TableName, progress, ct);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        AddLog($"ERRO nas FKs de '{table.TableName}': {ex.Message}", LogLevel.Error);
                    }
                }
            }
        }

        IsMigrating = false;

        var cancelled = ct.IsCancellationRequested;
        TableProgress    = 100;
        CurrentTableName = cancelled ? "Cancelado" : "Concluído";
        ProgressStats    = cancelled
            ? $"Migração cancelada após {done}/{total} tabelas"
            : $"{done}/{total} tabelas migradas com sucesso";
        MigrationDone    = true;

        AddLog(
            cancelled
                ? $"Migração cancelada: {done}/{total} tabelas processadas."
                : $"Migração finalizada: {done}/{total} tabelas.",
            done == total && !cancelled ? LogLevel.Success : LogLevel.Warning);

        _migrationCts.Dispose();
        _migrationCts = null;
    }

    private void AddLog(string message, LogLevel level)
    {
        Logs.Add(new LogEntry { Message = message, Level = level });
    }
}
