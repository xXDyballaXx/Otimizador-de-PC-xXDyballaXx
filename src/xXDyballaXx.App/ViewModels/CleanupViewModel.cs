using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed partial class CleanItem(CleanTarget target) : ObservableObject
{
    public CleanTarget Target { get; } = target;
    [ObservableProperty] bool isChecked;
    [ObservableProperty] bool canCheck;
    [ObservableProperty] string sizeText = "Medindo...";
    [ObservableProperty] string note = "";
    [ObservableProperty] bool needsAdminToMeasure;
    public long Bytes { get; private set; }

    public void Show(CleanSize s, bool blocked)
    {
        Bytes = s.Bytes;
        NeedsAdminToMeasure = !s.Accessible;
        CanCheck = s.Accessible && s.Files > 0 && !blocked;
        if (!CanCheck) IsChecked = false;
        SizeText = !s.Accessible ? "Tamanho protegido" : s.Files == 0 ? "Nada para limpar" : Text.Size(s.Bytes);
        Note = blocked ? "O navegador está aberto. Feche-o e clique em Medir de novo." : !s.Accessible ? "O Windows só mostra o tamanho para o administrador." : s.Files > 0 ? $"{s.Files} arquivo(s)" : "";
    }
}

public sealed partial class CleanupViewModel(AppServices s) : PageViewModel(s)
{
    [ObservableProperty] IReadOnlyList<CleanItem> items = [];
    [ObservableProperty] string total = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CleanCommand))] bool hasSelection;

    protected override async Task OnLoadAsync()
    {
        var chosen = Items.Where(i => i.IsChecked).Select(i => i.Target.Id).ToHashSet();
        var list = await Task.Run(() => S.Cleanup.Targets().Select(t => new CleanItem(t)).ToList());
        foreach (var i in list) i.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CleanItem.IsChecked)) UpdateTotal(); };
        Items = list;
        UpdateTotal();
        await Task.WhenAll(list.Select(async i =>
        {
            var (size, blocked) = await Task.Run(() => (S.Cleanup.Measure(i.Target), S.Cleanup.IsBlocked(i.Target)));
            i.Show(size, blocked);
            i.IsChecked = i.CanCheck && chosen.Contains(i.Target.Id);
        }));
    }

    void UpdateTotal()
    {
        var sel = Items.Where(i => i.IsChecked).ToList();
        HasSelection = sel.Count > 0;
        Total = sel.Count == 0 ? "Nenhum item marcado" : $"{sel.Count} item(ns) marcado(s): {Text.Size(sel.Sum(i => i.Bytes))}";
    }

    [RelayCommand] void SelectRecommended() { foreach (var i in Items) i.IsChecked = i.CanCheck && i.Target.Recommended; }

    [RelayCommand]
    async Task MeasureAdmin(CleanItem item) => await Op.RunAsync("Medindo " + item.Target.Name, true, async (p, ct) =>
    {
        var r = await S.Admin.RunAsync(new(AdminKind.Measure, Ids: [item.Target.Id]), p, ct);
        if (!r.Ok) throw new InvalidOperationException(S.Simulation ? "Na simulação não há permissão de administrador para medir esta pasta." : r.Message);
        item.Show(new(r.Bytes, r.Files), false);
        return $"{item.Target.Name}: {Text.Size(r.Bytes)}";
    });

    [RelayCommand(CanExecute = nameof(HasSelection))]
    async Task Clean()
    {
        var sel = Items.Where(i => i.IsChecked).ToList();
        var ask = new ConfirmRequest("Limpar estes itens?", [.. sel.Select(i => $"{i.Target.Name}: {i.SizeText}")], "Limpar")
        {
            Warning = "Arquivos limpos não podem ser recuperados." + (sel.Any(i => i.Target.Id == "shaders") ? " Limpar shaders pode causar travadinhas temporárias nos jogos." : ""),
            NeedsAdmin = sel.Any(i => i.Target.NeedsAdmin),
        };
        await ConfirmAndRunAsync(ask, "Limpando", true, async (p, ct) =>
        {
            long bytes = 0; int files = 0, skipped = 0; var notes = new List<string>();
            foreach (var t in sel.Select(i => i.Target).Where(t => !t.NeedsAdmin))
            {
                if (ct.IsCancellationRequested) break;
                p.Report(new(null, t.Name));
                var r = S.Cleanup.Clean(t, p, ct);
                Add(t.Name, r.Bytes, r.Files, r.Skipped, r.Note);
            }
            var admin = sel.Where(i => i.Target.NeedsAdmin).Select(i => i.Target).ToList();
            if (admin.Count > 0 && !ct.IsCancellationRequested)
            {
                var r = await S.Admin.RunAsync(new(AdminKind.Clean, Ids: [.. admin.Select(t => t.Id)]), p, ct);
                Add(string.Join(", ", admin.Select(t => t.Name)), r.Bytes, r.Files, r.Skipped, r.Message == "Concluído" ? null : r.Message);
            }
            return $"{(S.Simulation ? "Simulação: seriam liberados" : "Liberados")} {Text.Size(bytes)} em {files} arquivo(s). {skipped} em uso ou protegido(s) foram ignorados. {string.Join(" ", notes)}";

            void Add(string name, long b, int f, int sk, string? note)
            {
                bytes += b; files += f; skipped += sk;
                if (note is not null) notes.Add(note);
                S.History.AddInfo("Limpeza", name, $"{Text.Size(b)} em {f} arquivo(s); {sk} ignorado(s). {note}".Trim());
            }
        });
    }
}
