using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using xXDyballaXx.App.ViewModels;

namespace xXDyballaXx.App;

public partial class App : Application
{
    public bool Simulation { get; init; }
    public string? CaptureFolder { get; init; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) =>
        {
            a.Handled = true;
            if (CaptureFolder is not null) { File.WriteAllText(Path.Combine(CaptureFolder, "erro.txt"), a.Exception.ToString()); Shutdown(1); return; }
            MessageBox.Show("Ocorreu um erro inesperado:\n\n" + a.Exception.Message, "xXDyballaXx", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        var splash = new SplashWindow();
        splash.Show();
        var services = AppServices.Create(Simulation);
        var shell = new ShellViewModel(services);
        await Task.WhenAll(shell.InitializeAsync(), Task.Delay(CaptureFolder is null ? 1200 : 300));
        var main = new MainWindow { DataContext = shell };
        MainWindow = main;
        services.Dialogs.Owner = main;
        main.Closed += (_, _) => Shutdown();
        if (CaptureFolder is not null) Save(splash, "00-abertura");
        main.Show();
        splash.Close();
        if (CaptureFolder is not null) await CaptureAsync(shell, main);
    }

    /// <summary>Usado só no desenvolvimento: fotografa cada tela em simulação.</summary>
    async Task CaptureAsync(ShellViewModel shell, MainWindow main)
    {
        var s = shell.Services;
        if (!s.Simulation) throw new InvalidOperationException("Captura só roda em simulação.");
        var options = Core.TweakCatalog.Performance(s.Registry, s.System).Concat(Core.TweakCatalog.Privacy(s.Registry)).Concat(s.Startup.List()).Where(o => o.Read().Available).ToList();
        var before = options.Select(o => o.Read()).ToList();
        await s.History.ExecuteAsync(options.Select((o, i) => o.PlanFor(!before[i].IsOn)));
        var failed = s.History.Entries.Count(e => e.Status != Core.EntryStatus.Applied);
        await s.History.UndoAllAsync();
        var restored = options.Select(o => o.Read()).SequenceEqual(before);
        File.WriteAllText(Path.Combine(CaptureFolder!, "integracao.txt"), $"{options.Count} ajustes simulados; falhas: {failed}; tudo restaurado: {restored}; HAGS: {Core.TweakCatalog.Performance(s.Registry, s.System).Single(o => o.Id == "hags").Read().Text}");
        await s.History.ExecuteAsync(options.Take(3).Select((o, i) => o.PlanFor(!before[i].IsOn)));
        int n = 1;
        foreach (var item in shell.Items)
        {
            shell.Selected = item;
            await item.Page.LoadAsync();
            await Task.Delay(500);
            Save(main, $"{n++:00}-{item.Key}");
        }
        await DriveAsync(shell);
        Shutdown();
    }

    /// <summary>Usa os mesmos comandos dos botões, confirmando cada janela, para conferir os fluxos completos em simulação.</summary>
    async Task DriveAsync(ShellViewModel shell)
    {
        var log = new List<string>();
        int dialogs = 0;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            if (Windows.OfType<ConfirmWindow>().FirstOrDefault() is not { IsLoaded: true } w) return;
            Save(w, $"dialogo-{++dialogs}");
            w.DialogResult = true;
        };
        timer.Start();
        T Page<T>() where T : PageViewModel => shell.Items.Select(i => i.Page).OfType<T>().First();
        void Log(string step) => log.Add($"{step}: {shell.Op.Text}");

        var clean = Page<CleanupViewModel>(); clean.SelectRecommendedCommand.Execute(null);
        if (clean.CleanCommand.CanExecute(null)) { await clean.CleanCommand.ExecuteAsync(null); Log("Limpeza"); }
        var apps = Page<AppsViewModel>(); apps.Items.First(i => i.Suggested).IsChecked = true;
        await apps.RemoveCommand.ExecuteAsync(null); Log("Aplicativos");
        var privacy = shell.Items.First(i => i.Key == "privacidade").Page as OptionsViewModel;
        await privacy!.LoadAsync(); privacy.SelectRecommendedCommand.Execute(null);
        await privacy.ApplyCommand.ExecuteAsync(null); Log("Privacidade");
        var maint = Page<MaintenanceViewModel>();
        foreach (var i in maint.Items) { await maint.RunCommand.ExecuteAsync(i); Log(i.Task.Title); }
        var game = Page<GameViewModel>(); game.GamePath = @"C:\Simulado\jogo-que-nao-existe.exe"; game.Items[0].IsChecked = true;
        var running = game.StartCommand.ExecuteAsync(null);
        for (int i = 0; i < 50 && !game.IsActive; i++) await Task.Delay(100);
        log.Add($"Modo Jogo ativo: {game.IsActive}; {game.Status}");
        await game.StopCommand.ExecuteAsync(null); await running;
        log.Add($"Modo Jogo ativo: {game.IsActive}; {game.Status}");
        var history = Page<HistoryViewModel>(); await history.LoadAsync();
        await history.UndoAllCommand.ExecuteAsync(null); Log("Desfazer todas");
        log.Add($"Ainda por desfazer: {shell.Services.History.Entries.Count(e => e.CanUndo)}; janelas confirmadas: {dialogs}");
        timer.Stop();
        File.WriteAllLines(Path.Combine(CaptureFolder!, "fluxos.txt"), log);
    }

    void Save(Window w, string name)
    {
        var root = (FrameworkElement)w.Content;
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var r = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle((Brush)FindResource("Bg"), null, r);
            dc.DrawRectangle(new VisualBrush(root), null, r);
        }
        bmp.Render(dv);
        var enc = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        Directory.CreateDirectory(CaptureFolder!);
        using var f = File.Create(Path.Combine(CaptureFolder!, name + ".png"));
        enc.Save(f);
    }
}
