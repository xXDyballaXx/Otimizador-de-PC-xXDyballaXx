using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed class HistoryItem(HistoryEntry entry)
{
    public HistoryEntry Entry { get; } = entry;
    public string When => Entry.When.ToString("dd/MM/yyyy HH:mm");
    public bool CanUndo => Entry.CanUndo;
    public string StatusText => Entry.Status switch
    {
        EntryStatus.Applied => "Aplicado", EntryStatus.Pending => "Interrompido, pode ser desfeito", EntryStatus.Undone => "Desfeito", EntryStatus.Failed => "Não aplicado", _ => "Registro (não pode ser desfeito)"
    };
    public string Original => Entry.Changes.Count == 0 ? "" : "Valor original guardado: " + string.Join("; ", Entry.Changes.Select(c => $"{(c.Name == "" ? "plano ou animação" : c.Name)} = {c.Old?.Data ?? "não existia"}"));
}

public sealed partial class HistoryViewModel : PageViewModel
{
    [ObservableProperty] IReadOnlyList<HistoryItem> items = [];
    [ObservableProperty] string total = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(UndoAllCommand))] bool canUndoAny;

    public HistoryViewModel(AppServices s) : base(s) => s.History.Changed += () => Application.Current?.Dispatcher.BeginInvoke(Show);

    protected override Task OnLoadAsync() { Show(); return Task.CompletedTask; }
    void Show()
    {
        Items = [.. S.History.Entries.ToArray().Reverse().Select(e => new HistoryItem(e))];
        int n = Items.Count(i => i.CanUndo);
        CanUndoAny = n > 0;
        Total = Items.Count == 0 ? "Nada foi alterado ainda" : $"{Items.Count} registro(s), {n} podem ser desfeitos";
    }

    static bool Admin(IEnumerable<HistoryEntry> e) => e.Any(x => x.Changes.Any(c => c.RequiresAdmin));

    [RelayCommand]
    Task Undo(HistoryItem item) => ConfirmAndRunAsync(new("Desfazer esta mudança?", [item.Entry.Description, item.Original], "Desfazer") { NeedsAdmin = Admin([item.Entry]) },
        "Desfazendo", false, async (_, _) => { await S.History.UndoAsync(item.Entry); return "Mudança desfeita."; });

    [RelayCommand(CanExecute = nameof(CanUndoAny))]
    Task UndoAll()
    {
        var all = S.History.Entries.Where(e => e.CanUndo).ToList();
        return ConfirmAndRunAsync(new("Desfazer todas as mudanças?", [.. all.Select(e => e.Description)], "Desfazer todas")
        {
            NeedsAdmin = Admin(all), Warning = "Limpezas e aplicativos removidos não voltam por aqui."
        }, "Desfazendo tudo", false, async (_, _) => { await S.History.UndoAllAsync(); return "Todas as mudanças foram desfeitas. Reinicie o PC para completar."; });
    }
}

public sealed partial class AboutViewModel(AppServices s) : PageViewModel(s)
{
    public string Version { get; } = "Versão " + typeof(AboutViewModel).Assembly.GetName().Version!.ToString(3);
    public bool IsReal => !S.Simulation;
    public string DataFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "xXDyballaXx");
    [RelayCommand] void OpenSimulation() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--simulacao") { UseShellExecute = true });
}
