using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App;

/// <summary>Tarefa em andamento (uma por vez), mostrada na barra inferior com progresso e cancelar.</summary>
public sealed partial class Operation : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] bool isBusy;
    [ObservableProperty] string title = "";
    [ObservableProperty] string text = "Pronto. Nada é alterado sem a sua confirmação.";
    [ObservableProperty] double value;
    [ObservableProperty] bool indeterminate;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CancelCommand))] bool canCancel;
    CancellationTokenSource? _cts;
    public bool IsIdle => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    void Cancel() { CanCancel = false; Text = "Cancelando com segurança..."; _cts?.Cancel(); }

    /// <summary>O texto devolvido pelo trabalho fica visível como resultado.</summary>
    public async Task<bool> RunAsync(string title, bool cancellable, Func<IProgress<OpProgress>, CancellationToken, Task<string>> work)
    {
        if (IsBusy) return false;
        using var cts = _cts = new CancellationTokenSource();
        (IsBusy, Title, Text, Value, Indeterminate, CanCancel) = (true, title, "Preparando...", 0, true, cancellable);
        bool active = true;
        var progress = new Progress<OpProgress>(p =>
        {
            if (!active) return; // aviso atrasado, depois do fim
            if (!cts.IsCancellationRequested) Text = p.Text;
            Indeterminate = p.Fraction is null;
            Value = p.Fraction ?? 0;
        });
        try
        {
            var result = await work(progress, cts.Token);
            active = false;
            Text = result;
            return true;
        }
        catch (OperationCanceledException) { active = false; Text = "Cancelado. O que já tinha sido concluído está no Histórico."; return false; }
        catch (Exception e) { active = false; Text = "Não foi possível concluir: " + e.Message; return false; }
        finally { (IsBusy, CanCancel, Indeterminate, Title) = (false, false, false, ""); _cts = null; }
    }
}
