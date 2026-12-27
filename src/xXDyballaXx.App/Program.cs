using xXDyballaXx.Core;

namespace xXDyballaXx.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Processo auxiliar elevado: executa uma única ação da lista permitida e fecha, sem janela.
        if (args is [ElevatedGateway.Argument, var pipe])
            return AdminHelper.RunAsync(pipe, AppServices.CreateRealExecutor()).GetAwaiter().GetResult();

        bool simulation = args.Contains("--simulacao");
        string? capture = null;
#if DEBUG
        // "dotnet run" abre em simulação por segurança; use "-- --real" para valer.
        simulation = !args.Contains("--real");
        var i = Array.IndexOf(args, "--captura");
        if (i >= 0 && i + 1 < args.Length) { capture = args[i + 1]; simulation = true; }
#endif
        using var single = new Mutex(true, "xXDyballaXx-" + (simulation ? "simulacao" : "real"), out var first);
        if (!first && capture is null)
        {
            System.Windows.MessageBox.Show("O xXDyballaXx já está aberto.", "xXDyballaXx");
            return 0;
        }
        var app = new App { Simulation = simulation, CaptureFolder = capture };
        app.InitializeComponent();
        return app.Run();
    }
}
