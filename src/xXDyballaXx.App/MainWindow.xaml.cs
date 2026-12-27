using System.ComponentModel;
using System.Windows;
using xXDyballaXx.App.ViewModels;

namespace xXDyballaXx.App;

public partial class MainWindow : Window
{
    bool _closing;
    public MainWindow() => InitializeComponent();

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closing || DataContext is not ShellViewModel shell) return;
        if (shell.Op.IsBusy)
        {
            e.Cancel = true;
            shell.Services.Dialogs.Info("Há uma tarefa em andamento. Espere terminar ou cancele antes de fechar.");
            return;
        }
        if (shell.Game is not { IsActive: true } game) return;
        // Só fecha depois de devolver tudo ao que era antes do Modo Jogo.
        e.Cancel = true;
        if (!shell.Services.Dialogs.Confirm(new("Fechar o aplicativo?", ["O Modo Jogo está ativo. Ele será encerrado e tudo será restaurado."], "Restaurar e fechar")).Ok) return;
        await game.StopAsync();
        _closing = true;
        Close();
    }
}
