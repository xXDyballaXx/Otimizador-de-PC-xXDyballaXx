using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public abstract partial class PageViewModel(AppServices services) : ObservableObject
{
    protected AppServices S { get; } = services;
    public Operation Op => S.Op;
    [ObservableProperty] bool isLoading;
    Task? _loading;

    /// <summary>Lê o estado atual ao abrir a tela. Chamadas simultâneas aproveitam a mesma leitura.</summary>
    public Task LoadAsync() => _loading is { IsCompleted: false } ? _loading : _loading = LoadCore();
    async Task LoadCore()
    {
        IsLoading = true;
        try { await OnLoadAsync(); }
        catch (Exception e) { Op.Text = "Falha ao ler o estado: " + e.Message; }
        finally { IsLoading = false; }
    }
    protected virtual Task OnLoadAsync() => Task.CompletedTask;
    public virtual void OnShown() { }
    public virtual void OnHidden() { }

    [RelayCommand] Task Refresh() => LoadAsync();

    /// <summary>Confirma, mede antes, cria o ponto de restauração se pedido, executa, mede depois e recarrega a tela.</summary>
    protected async Task ConfirmAndRunAsync(ConfirmRequest request, string title, bool cancellable, Func<IProgress<OpProgress>, CancellationToken, Task<string>> work)
    {
        if (Op.IsBusy) return;
        var answer = S.Dialogs.Confirm(request);
        if (!answer.Ok) return;
        await Op.RunAsync(title, cancellable, async (p, ct) =>
        {
            if (S.Measure.Data.Before is null) S.Measure.SetBefore(await Task.Run(MeasurementService.Take));
            if (answer.RestorePoint)
            {
                p.Report(new(null, "Criando ponto de restauração..."));
                var r = await S.Admin.RunAsync(new(AdminKind.Maintenance, Ids: ["restore-point"]), p);
                S.History.AddInfo("Manutenção", "Ponto de restauração", r.Message);
                if (!r.Ok) throw new InvalidOperationException("O ponto de restauração não foi criado, então nada foi alterado. " + r.Message);
            }
            ct.ThrowIfCancellationRequested();
            try { return await Task.Run(() => work(p, ct)); }
            finally { S.Measure.SetAfter(await Task.Run(MeasurementService.Take)); }
        });
        await LoadAsync();
    }

    protected static string Summary(IReadOnlyList<HistoryEntry> r)
    {
        int ok = r.Count(e => e.Status == EntryStatus.Applied), bad = r.Count - ok;
        return bad == 0 ? $"{ok} ajuste(s) aplicado(s). Você pode desfazer no Histórico."
            : $"{ok} ajuste(s) aplicado(s) e {bad} não aplicado(s): {r.First(e => e.Status != EntryStatus.Applied).Detail}";
    }
}

public sealed record NavItem(string Key, string Title, string Glyph, PageViewModel Page);

public sealed partial class ShellViewModel : ObservableObject
{
    public AppServices Services { get; }
    public Operation Op => Services.Op;
    public GameViewModel? Game => Items.Select(i => i.Page).OfType<GameViewModel>().FirstOrDefault();
    public bool Simulation => Services.Simulation;
    public IReadOnlyList<NavItem> Items { get; }
    [ObservableProperty] NavItem selected;

    public ShellViewModel(AppServices s)
    {
        Services = s;
        Items =
        [
            new("inicio", "Início", "\uE80F", new HomeViewModel(s, Navigate)),
            new("limpeza", "Limpeza", "\uE74D", new CleanupViewModel(s)),
            new("aplicativos", "Aplicativos", "\uE71D", new AppsViewModel(s)),
            new("inicializacao", "Inicialização", "\uE7E8", new OptionsViewModel(s, "Inicialização", "Escolha o que abre junto com o Windows. Desativar não apaga o programa: ele continua funcionando quando você o abre.", false, s.Startup.List)),
            new("desempenho", "Desempenho", "\uEC4A", new PerformanceViewModel(s)),
            new("jogo", "Modo Jogo", "\uE7FC", new GameViewModel(s)),
            new("privacidade", "Privacidade", "\uE72E", new OptionsViewModel(s, "Privacidade", "Reduza anúncios, sugestões e coleta de dados opcional. O antivírus, o firewall e o Windows Update não são tocados.", true, () => TweakCatalog.Privacy(s.Registry))),
            new("manutencao", "Manutenção", "\uE90F", new MaintenanceViewModel(s)),
            new("historico", "Histórico", "\uE81C", new HistoryViewModel(s)),
            new("sobre", "Sobre", "\uE946", new AboutViewModel(s)),
        ];
        selected = Items[0];
    }

    public async Task InitializeAsync() { await Items[0].Page.LoadAsync(); Items[0].Page.OnShown(); if (Game is { } g) await g.RecoverAsync(); }

    partial void OnSelectedChanged(NavItem? oldValue, NavItem newValue)
    {
        oldValue?.Page.OnHidden();
        newValue.Page.OnShown();
        if (!Op.IsBusy) _ = newValue.Page.LoadAsync();
    }

    void Navigate(string key) { if (Items.FirstOrDefault(i => i.Key == key) is { } i) Selected = i; }
}
