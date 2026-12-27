using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed partial class RunningItem(RunningApp app) : ObservableObject
{
    public RunningApp App { get; } = app;
    [ObservableProperty] bool isChecked;
    public string Detail => $"{Text.Size(App.Memory)} em {App.Count} processo(s)";
}

public sealed partial class GameViewModel(AppServices s) : PageViewModel(s)
{
    CancellationTokenSource? _watch;
    GamePreferences? _prefs;
    [ObservableProperty] IReadOnlyList<RunningItem> items = [];
    [ObservableProperty] IReadOnlyList<string> profile = [];
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCommand)), NotifyPropertyChangedFor(nameof(GameName))] string? gamePath;
    [ObservableProperty] bool force;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsStopped)), NotifyCanExecuteChangedFor(nameof(StartCommand)), NotifyCanExecuteChangedFor(nameof(StopCommand))] bool isActive;
    [ObservableProperty] string status = "Desativado";
    public bool IsStopped => !IsActive;
    public string GameName => GamePath is null ? "Nenhum jogo escolhido" : Path.GetFileNameWithoutExtension(GamePath);

    protected override async Task OnLoadAsync()
    {
        if (_prefs is null) { _prefs = await Task.Run(S.Game.LoadPreferences); GamePath = _prefs.GamePath; }
        if (IsActive) return;
        var chosen = Items.Count > 0 ? Items.Where(i => i.IsChecked).Select(i => i.App.Path).ToList() : _prefs.Close;
        var (apps, plan) = await Task.Run(() => (S.Processes.List(), S.Game.Profile()));
        Items = [.. apps.Select(a => new RunningItem(a) { IsChecked = chosen.Contains(a.Path, StringComparer.OrdinalIgnoreCase) })];
        Profile = plan.Count > 0 ? [.. plan.Select(p => p.Description)] : ["Os ajustes do Windows já estão prontos para jogos. Só os programas marcados serão fechados."];
    }

    [RelayCommand]
    void ChooseGame()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Escolha o executável do jogo", Filter = "Programas (*.exe)|*.exe" };
        if (d.ShowDialog(S.Dialogs.Owner) == true) GamePath = d.FileName;
    }
    [RelayCommand] void UseRunning(RunningItem item) { item.IsChecked = false; GamePath = item.App.Path; }

    bool CanStart => !IsActive && GamePath is not null;
    [RelayCommand(CanExecute = nameof(CanStart))]
    async Task Start()
    {
        var close = Items.Where(i => i.IsChecked && !i.App.Path.Equals(GamePath, StringComparison.OrdinalIgnoreCase)).Select(i => i.App).ToList();
        var plan = S.Game.Profile();
        var ask = new ConfirmRequest($"Ativar o Modo Jogo para {GameName}?", [.. plan.Select(p => "Temporário: " + p.Description), .. close.Select(a => "Fechar: " + a.Title), .. plan.Count + close.Count == 0 ? new[] { "Nada precisa mudar: o app só vai acompanhar o jogo." } : []], "Ativar")
        {
            Warning = close.Count == 0 ? null : "Salve seu trabalho antes." + (Force ? " Fechar à força perde o que não foi salvo." : "") + " Os programas serão reabertos ao sair do jogo, mas não necessariamente nas mesmas abas ou janelas."
        };
        if (!S.Dialogs.Confirm(ask).Ok) return;
        S.Game.SavePreferences(new() { GamePath = GamePath, Close = [.. close.Select(c => c.Path)] });
        IReadOnlyList<string> notes = [];
        bool ok = await Op.RunAsync("Ativando o Modo Jogo", false, async (_, _) =>
        {
            notes = await Task.Run(() => S.Game.StartAsync(GameName, close, Force));
            return "Modo Jogo ativo. " + string.Join(" ", notes);
        });
        if (S.Game.Active is null) return;
        IsActive = true;
        if (!ok) { await StopAsync(); return; }
        Status = $"Ativo. Aguardando {GameName} abrir...";
        _watch = new();
        try
        {
            var ui = new Progress<bool>(r => { if (IsActive) Status = r ? $"Ativo. {GameName} está em execução." : "O jogo fechou. Restaurando..."; });
            await Task.Run(() => S.Game.WaitForExitAsync(((IProgress<bool>)ui).Report, _watch.Token));
        }
        catch (OperationCanceledException) { return; } // quem cancelou já restaura
        await StopAsync();
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    Task Stop() => StopAsync();

    /// <summary>Restaura tudo. Também é chamado ao fechar a janela.</summary>
    public async Task StopAsync()
    {
        if (S.Game.Active is null) return;
        _watch?.Cancel();
        var notes = await Task.Run(S.Game.RestoreAsync);
        IsActive = false;
        Status = notes.Count == 0 ? "Desativado. Tudo foi restaurado." : "Desativado com avisos: " + string.Join(" ", notes);
        Op.Text = Status;
        await LoadAsync();
    }

    /// <summary>Se o app foi interrompido com o Modo Jogo ligado, desfaz na próxima abertura.</summary>
    public async Task RecoverAsync()
    {
        if (!S.Game.HasInterruptedSession()) return;
        var notes = await Task.Run(S.Game.RestoreAsync);
        Op.Text = "O Modo Jogo tinha sido interrompido e foi restaurado agora. " + string.Join(" ", notes);
    }
}
