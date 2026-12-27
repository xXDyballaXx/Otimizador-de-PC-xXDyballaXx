using System.IO;
using System.Windows;
using xXDyballaXx.Core;

namespace xXDyballaXx.App;

/// <summary>Monta todos os serviços: reais ou simulados. As telas não sabem a diferença.</summary>
public sealed class AppServices
{
    public required bool Simulation { get; init; }
    public required IRegistryStore Registry { get; init; }
    public required ISystemControls System { get; init; }
    public required IAdminGateway Admin { get; init; }
    public required HistoryService History { get; init; }
    public required MeasurementService Measure { get; init; }
    public required CleanupEngine Cleanup { get; init; }
    public required IAppManager Apps { get; init; }
    public required StartupService Startup { get; init; }
    public required IProcessControl Processes { get; init; }
    public required GameModeService Game { get; init; }
    public Operation Op { get; } = new();
    public Dialogs Dialogs { get; } = new();

    public static AdminExecutor CreateRealExecutor() => CreateExecutor(new WindowsRegistry(), new(KnownFolders.Real(), new WindowsRecycleBin(), false),
        new(new CommandRunner(), new WindowsRestorePoints(), StorageInfo.Drives));
    static AdminExecutor CreateExecutor(IRegistryStore registry, CleanupEngine cleanup, MaintenanceService maintenance) =>
        new AdminExecutor(registry).Handle(AdminKind.Clean, cleanup.HandleAdmin).Handle(AdminKind.Measure, cleanup.HandleAdmin).Handle(AdminKind.Maintenance, maintenance.HandleAdmin);

    public static AppServices Create(bool simulation)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "xXDyballaXx");
        string? Data(string file) => simulation ? null : Path.Combine(folder, file); // na simulação nada vai para o disco
        IRegistryStore registry = simulation ? new SimulatedRegistry(new WindowsRegistry()) : new WindowsRegistry();
        ISystemControls system = simulation ? new SimulatedSystemControls(new WindowsSystemControls()) : new WindowsSystemControls();
        var cleanup = new CleanupEngine(KnownFolders.Real(), new WindowsRecycleBin(), simulation);
        IAdminGateway admin = simulation ? CreateExecutor(registry, cleanup, new(new SimulatedRunner(), new SimulatedRestorePoints(), StorageInfo.Drives)) : new ElevatedGateway(Environment.ProcessPath!);
        var history = new HistoryService(new(registry, system, admin), Data("historico.json"));
        IProcessControl processes = simulation ? new SimulatedProcessControl(new WindowsProcessControl()) : new WindowsProcessControl();
        return new()
        {
            Processes = processes, Game = new(history, registry, system, processes, Data("modo-jogo.json"), Data("preferencias-jogo.json")),
            Simulation = simulation, Registry = registry, System = system, Admin = admin,
            History = history,
            Measure = new(Data("medicoes.json")), Cleanup = cleanup,
            Startup = StartupService.Real(registry),
            Apps = simulation ? new SimulatedAppManager(new WindowsAppManager(registry).List) : new WindowsAppManager(registry),
        };
    }
}

public sealed class Dialogs
{
    public Window? Owner { get; set; }
    /// <summary>Mostra a lista do que vai mudar e só devolve verdadeiro se a pessoa confirmar.</summary>
    public ConfirmResult Confirm(ConfirmRequest request)
    {
        var w = new ConfirmWindow { Owner = Owner, DataContext = request };
        return new(w.ShowDialog() == true, request.RestorePoint);
    }
    public void Info(string text) => Confirm(new("Aviso", [text], "Entendi") { OnlyOk = true });
}

public sealed record ConfirmResult(bool Ok, bool RestorePoint);

public sealed class ConfirmRequest(string title, IReadOnlyList<string> items, string action)
{
    public string Title { get; } = title;
    public IReadOnlyList<string> Items { get; } = items;
    public string Action { get; } = action;
    public string? Warning { get; init; }
    public bool NeedsAdmin { get; init; }
    public bool OfferRestorePoint { get; init; }
    public bool RestorePoint { get; set; }
    public bool OnlyOk { get; init; }
}
