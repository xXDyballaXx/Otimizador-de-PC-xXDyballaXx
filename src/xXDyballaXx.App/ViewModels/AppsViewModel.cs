using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed partial class AppItem(AppEntry app) : ObservableObject
{
    public AppEntry App { get; } = app;
    [ObservableProperty] bool isChecked;
    public bool CanCheck => App.Category != AppCategory.Protected;
    public bool Suggested => App.Category == AppCategory.Suggested;
    public bool Protected => !CanCheck;
    public string Detail => string.Join("  •  ", new[] { App.IsStore ? "Loja" : "Programa", App.Publisher, App.Version, App.Size is { } s ? Text.Size(s) : "" }.Where(x => x.Length > 0));
}

public sealed partial class AppsViewModel(AppServices s) : PageViewModel(s)
{
    List<AppItem> _all = [];
    [ObservableProperty] IReadOnlyList<AppItem> items = [];
    [ObservableProperty] string search = "";
    [ObservableProperty] bool showProtected;
    [ObservableProperty] string total = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RemoveCommand))] bool hasSelection;

    partial void OnSearchChanged(string value) => Filter();
    partial void OnShowProtectedChanged(bool value) => Filter();

    protected override async Task OnLoadAsync()
    {
        _all = await Task.Run(() => S.Apps.List().Select(a => new AppItem(a)).ToList());
        foreach (var i in _all) i.PropertyChanged += (_, _) => Update();
        Filter();
    }

    void Filter()
    {
        Items = _all.Where(i => (ShowProtected || i.CanCheck) && (i.App.Name + i.App.Publisher).Contains(Search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        Update();
    }
    void Update()
    {
        int n = _all.Count(i => i.IsChecked);
        HasSelection = n > 0;
        Total = $"{Items.Count} na lista, {n} marcado(s)";
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    async Task Remove()
    {
        var sel = _all.Where(i => i.IsChecked).Select(i => i.App).ToList();
        await ConfirmAndRunAsync(new("Remover estes aplicativos?", [.. sel.Select(a => a.Name)], "Remover")
        {
            Warning = "Remover não pode ser desfeito pelo Histórico: para ter o aplicativo de volta, será preciso instalá-lo de novo. Dados salvos dentro dele podem ser perdidos.",
            OfferRestorePoint = true,
        }, "Removendo aplicativos", true, async (p, ct) =>
        {
            int ok = 0; var errors = new List<string>();
            foreach (var a in sel)
            {
                ct.ThrowIfCancellationRequested(); // só para entre um aplicativo e outro
                try { S.History.AddInfo("Aplicativos", a.Name, await S.Apps.RemoveAsync(a, p, ct)); ok++; }
                catch (Exception e) when (e is not OperationCanceledException) { S.History.AddInfo("Aplicativos", a.Name, "Não removido: " + e.Message); errors.Add(e.Message); }
            }
            return $"{ok} de {sel.Count} processado(s). Veja o resultado de cada um no Histórico. {string.Join(" ", errors)}";
        });
    }
}
