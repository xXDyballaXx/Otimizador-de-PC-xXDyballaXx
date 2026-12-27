using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

namespace xXDyballaXx.Core;

public sealed record MaintenanceTask(string Id, string Title, string What, string Gain, Risk Risk, bool Cancellable);

public interface ICommandRunner
{
    Task<(int Exit, IReadOnlyList<string> Lines)> RunAsync(string exe, string args, Encoding encoding, Action<string> onLine, CancellationToken ct);
}
public interface IRestorePoints { AdminResult Create(); }

public sealed partial class MaintenanceService(ICommandRunner runner, IRestorePoints points, Func<IReadOnlyList<DriveSummary>> drives)
{
    public const string RestorePoint = "restore-point", Sfc = "sfc", DismScan = "dism-scan", DismRestore = "dism-restore", Optimize = "optimize";

    public static IReadOnlyList<MaintenanceTask> Tasks { get; } =
    [
        new(RestorePoint, "Criar ponto de restauração", "Guarda uma cópia das configurações do sistema para você voltar atrás se algo der errado. O Windows cria no máximo um a cada 24 horas.", "Ganho esperado: segurança, não velocidade.", Risk.Low, false),
        new(Sfc, "Verificar arquivos do sistema (SFC)", "Procura arquivos do Windows danificados e conserta com cópias guardadas no próprio PC. Costuma demorar vários minutos e não pode ser interrompido.", "Ganho esperado: resolve erros e travamentos causados por arquivos danificados. Não aumenta o FPS.", Risk.Low, false),
        new(DismScan, "Verificar a imagem do Windows (DISM)", "Só verifica se as cópias usadas nos reparos estão boas. Não altera nada e não baixa nada.", "Ganho esperado: descobrir se é preciso reparar.", Risk.Low, true),
        new(DismRestore, "Reparar a imagem do Windows (DISM)", "Conserta as cópias usadas nos reparos. Atenção: o Windows pode baixar arquivos da Microsoft pela internet. Use só se a verificação apontar problema. Não pode ser interrompido.", "Ganho esperado: permite que o SFC conserte arquivos que não conseguiu.", Risk.Medium, false),
    ];

    /// <summary>TRIM só em SSD, desfragmentação só em HD. Tipo desconhecido: nada é feito.</summary>
    public static string? OptimizeArguments(DriveSummary d) => d.IsSsd switch { true => $"{d.Letter} /L /U", false => $"{d.Letter} /D /U", _ => null };

    public async Task<AdminResult> HandleAdmin(AdminRequest r, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        switch (r.Ids?.FirstOrDefault())
        {
            case RestorePoint: return await Task.Run(points.Create);
            case Sfc: return await Run("sfc.exe", "/scannow", Encoding.Unicode, "Verificando arquivos do sistema", CancellationToken.None);
            case DismScan: return await Run("Dism.exe", "/Online /Cleanup-Image /ScanHealth", Oem(), "Verificando a imagem do Windows", ct);
            case DismRestore: return await Run("Dism.exe", "/Online /Cleanup-Image /RestoreHealth", Oem(), "Reparando a imagem do Windows", CancellationToken.None);
            case Optimize:
                // O tipo do disco é lido de novo aqui, sem confiar em quem pediu.
                var d = drives().FirstOrDefault(x => x.Letter.Equals(r.Drive, StringComparison.OrdinalIgnoreCase));
                if (d is null) return new(false, "Disco não encontrado.");
                if (OptimizeArguments(d) is not { } args) return new(false, "O tipo do disco não foi identificado, então ele não será otimizado.");
                return await Run("defrag.exe", args, Oem(), (d.IsSsd == true ? "Enviando TRIM para " : "Desfragmentando ") + d.Letter, ct);
            default: return new(false, "Tarefa não permitida.");
        }

        async Task<AdminResult> Run(string exe, string args, Encoding enc, string label, CancellationToken token)
        {
            progress?.Report(new(null, label + "..."));
            var (exit, lines) = await runner.RunAsync(Path.Combine(Environment.SystemDirectory, exe), args, enc, l =>
            {
                if (ParsePercent(l) is { } p) progress?.Report(new(p, $"{label}: {p:P0}"));
            }, token);
            // O texto final vem do próprio Windows: não interpretamos nem prometemos resultado.
            var tail = string.Join(" ", lines.Where(l => ParsePercent(l) is null).TakeLast(3));
            return new(exit == 0, exit == 0 ? $"Resposta do Windows: {tail}" : $"O Windows devolveu o código {exit}. {tail}");
        }
    }

    static Encoding Oem()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.OEMCodePage);
    }

    public static double? ParsePercent(string line) => Percent().Match(line) is { Success: true } m
        && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v <= 100 ? v / 100 : null;
    [GeneratedRegex(@"(\d{1,3}(?:[.,]\d+)?)\s*%")] private static partial Regex Percent();
}

public sealed class CommandRunner : ICommandRunner
{
    public async Task<(int, IReadOnlyList<string>)> RunAsync(string exe, string args, Encoding encoding, Action<string> onLine, CancellationToken ct)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = encoding })!;
        using var reg = ct.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
        var lines = new List<string>();
        var sb = new StringBuilder();
        var buf = new char[256];
        void Flush()
        {
            var l = sb.ToString().Trim('\0', ' ', '\uFEFF');
            sb.Clear();
            if (l.Length > 0) { lines.Add(l); onLine(l); }
        }
        // As ferramentas usam só \r para atualizar a porcentagem, por isso a leitura é feita em blocos.
        for (int n; (n = await p.StandardOutput.ReadAsync(buf)) > 0;)
            for (int i = 0; i < n; i++)
                if (buf[i] is '\r' or '\n') Flush(); else sb.Append(buf[i]);
        Flush();
        await p.WaitForExitAsync();
        ct.ThrowIfCancellationRequested();
        return (p.ExitCode, lines);
    }
}

public sealed class SimulatedRunner : ICommandRunner
{
    public List<string> Commands { get; } = [];
    public async Task<(int, IReadOnlyList<string>)> RunAsync(string exe, string args, Encoding encoding, Action<string> onLine, CancellationToken ct)
    {
        Commands.Add(Path.GetFileName(exe) + " " + args);
        for (int i = 0; i <= 100; i += 20) { ct.ThrowIfCancellationRequested(); onLine($"{i}%"); await Task.Delay(30, ct); }
        return (0, ["Simulação: nenhum comando foi executado."]);
    }
}

public sealed class SimulatedRestorePoints : IRestorePoints
{
    public AdminResult Create() => new(true, "Simulação: nenhum ponto foi criado.");
}

public sealed class WindowsRestorePoints : IRestorePoints
{
    static (uint Seq, DateTime When)? Latest()
    {
        using var s = new ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber,CreationTime FROM SystemRestore");
        using var r = s.Get();
        return r.Cast<ManagementObject>().Select(o => ((uint, DateTime)?)(Convert.ToUInt32(o["SequenceNumber"]), ManagementDateTimeConverter.ToDateTime($"{o["CreationTime"]}")))
            .OrderByDescending(x => x!.Value.Item1).FirstOrDefault();
    }

    public AdminResult Create()
    {
        const string help = "A Proteção do Sistema pode estar desligada. Procure por \"Criar ponto de restauração\" no menu Iniciar para ligá-la.";
        try
        {
            var before = Latest();
            using var c = new ManagementClass(@"root\default", "SystemRestore", null);
            using var a = c.GetMethodParameters("CreateRestorePoint");
            a["Description"] = "xXDyballaXx"; a["RestorePointType"] = 12; a["EventType"] = 100;
            using var res = c.InvokeMethod("CreateRestorePoint", a, null);
            var code = Convert.ToUInt32(res["ReturnValue"]);
            if (code != 0) return new(false, $"O Windows não criou o ponto (código {code}). {help}");
            var after = Latest();
            if (after is not null && after.Value.Seq != before?.Seq) return new(true, "Ponto de restauração criado.");
            return after is { } old && old.When > DateTime.Now.AddHours(-24)
                ? new(true, $"O Windows não criou outro ponto porque já existe um recente, de {old.When:dd/MM/yyyy HH:mm}. Ele continua valendo.")
                : new(false, "O Windows não confirmou a criação do ponto. " + help);
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return new(false, $"{e.Message} {help}"); }
    }
}
