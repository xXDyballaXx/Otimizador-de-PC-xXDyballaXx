using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace xXDyballaXx.Core;

public enum AdminKind { Registry, Clean, Measure, Maintenance }

/// <summary>Pedido ao processo auxiliar. Só carrega identificadores de listas fixas, nunca comandos ou caminhos livres.</summary>
public sealed record AdminRequest(AdminKind Kind, List<SettingChange>? Changes = null, List<string>? Ids = null, string? Drive = null);
public sealed record AdminResult(bool Ok, string Message, long Bytes = 0, int Files = 0, int Skipped = 0);
public sealed record OpProgress(double? Fraction, string Text);

public interface IAdminGateway
{
    Task<AdminResult> RunAsync(AdminRequest request, IProgress<OpProgress>? progress = null, CancellationToken ct = default);
}

/// <summary>Executa os pedidos. Roda dentro do processo elevado ou, na simulação, sobre serviços simulados.</summary>
public sealed class AdminExecutor(IRegistryStore registry) : IAdminGateway
{
    readonly Dictionary<AdminKind, Func<AdminRequest, IProgress<OpProgress>?, CancellationToken, Task<AdminResult>>> _handlers = [];

    public AdminExecutor Handle(AdminKind kind, Func<AdminRequest, IProgress<OpProgress>?, CancellationToken, Task<AdminResult>> handler)
    {
        _handlers[kind] = handler;
        return this;
    }

    public async Task<AdminResult> RunAsync(AdminRequest request, IProgress<OpProgress>? progress = null, CancellationToken ct = default)
    {
        if (request.Kind == AdminKind.Registry) return ApplyRegistry(request.Changes ?? []);
        return _handlers.TryGetValue(request.Kind, out var h) ? await h(request, progress, ct) : new(false, "Ação não permitida.");
    }

    AdminResult ApplyRegistry(List<SettingChange> changes)
    {
        if (changes.FirstOrDefault(c => !AdminPolicy.IsAllowed(c)) is { } bad)
            return new(false, $"Alteração fora da lista permitida: {bad.Name}");
        var done = new Stack<(SettingChange, RegValue?)>();
        try
        {
            foreach (var c in changes)
            {
                var before = registry.Get(c.Hive, c.Path, c.Name);
                Write(c, c.New);
                done.Push((c, before));
            }
            return new(true, "Concluído");
        }
        catch (Exception e)
        {
            while (done.TryPop(out var d))
                try { Write(d.Item1, d.Item2); } catch { /* melhor esforço ao voltar atrás */ }
            return new(false, "Falha ao gravar: " + e.Message);
        }
    }

    void Write(SettingChange c, RegValue? v)
    {
        if (v is null) registry.Delete(c.Hive, c.Path, c.Name); else registry.Set(c.Hive, c.Path, c.Name, v);
    }
}

/// <summary>Lista fechada do que o processo elevado aceita gravar no registro.</summary>
public static class AdminPolicy
{
    public const string GraphicsDrivers = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    public const string AppPrivacy = @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy";
    public const string Dsh = @"SOFTWARE\Policies\Microsoft\Dsh";
    public const string DataCollection = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
    public const string Approved = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    static readonly HashSet<string> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        GraphicsDrivers + "|HwSchMode",
        AppPrivacy + "|LetAppsRunInBackground",
        Dsh + "|AllowNewsAndInterests",
        DataCollection + "|AllowTelemetry",
    };
    static readonly HashSet<string> StartupKeys = new(StringComparer.OrdinalIgnoreCase)
    { Approved + "Run", Approved + "Run32", Approved + "StartupFolder" };

    public static bool IsAllowed(SettingChange c)
    {
        if (c.Target != ChangeTarget.Registry || c.Hive != RegHive.LocalMachine) return false;
        if (Values.Contains(c.Path + "|" + c.Name)) return c.New is null || c.New.AsInt() is >= 0 and <= 3;
        if (StartupKeys.Contains(c.Path) && c.Name.Length is > 0 and < 256 && !StartupProtection.IsProtected(c.Name))
            return c.New is null || c.New.AsBytes() is { Length: 12 };
        return false;
    }
}

public static class StartupProtection
{
    static readonly string[] Names = ["SecurityHealth", "Windows Defender", "WindowsDefender"];
    public static bool IsProtected(string name) => Names.Contains(name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Abre o próprio .exe como administrador (UAC) para uma única ação e conversa com ele por um canal local.</summary>
public sealed class ElevatedGateway(string exePath) : IAdminGateway
{
    public const string Argument = "--auxiliar-admin";

    public async Task<AdminResult> RunAsync(AdminRequest request, IProgress<OpProgress>? progress = null, CancellationToken ct = default)
    {
        var name = "xXDyballaXx-" + Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Process proc;
        try
        {
            proc = Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true, Verb = "runas", ArgumentList = { Argument, name } })
                ?? throw new InvalidOperationException("O processo auxiliar não abriu.");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return new(false, "Permissão de administrador recusada. Nada foi alterado.");
        }
        using (proc)
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(60));
            await pipe.WaitForConnectionAsync(wait.Token);
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(request));
            // Cancelar é um pedido: esperamos o auxiliar parar com segurança e devolver o resultado.
            await using var reg = ct.Register(() => { try { writer.WriteLine("CANCELAR"); } catch { } });
            while (await reader.ReadLineAsync() is { } line)
            {
                var msg = JsonSerializer.Deserialize<PipeMessage>(line);
                if (msg?.Progress is { } p) progress?.Report(p);
                if (msg?.Result is { } r) return r;
            }
            return new(false, "O processo auxiliar foi encerrado antes de terminar.");
        }
    }
}

public sealed record PipeMessage(OpProgress? Progress = null, AdminResult? Result = null);

/// <summary>Lado elevado do canal.</summary>
public static class AdminHelper
{
    public static async Task<int> RunAsync(string pipeName, IAdminGateway executor)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(10_000);
        using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
        await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        var gate = new Lock();
        void Send(PipeMessage m) { lock (gate) try { writer.WriteLine(JsonSerializer.Serialize(m)); } catch (IOException) { } }

        var request = JsonSerializer.Deserialize<AdminRequest>(await reader.ReadLineAsync() ?? "null");
        if (request is null) return 2;
        using var cts = new CancellationTokenSource();
        // "CANCELAR" ou o fechamento do aplicativo principal interrompem a tarefa.
        _ = Task.Run(async () => { try { await reader.ReadLineAsync(); cts.Cancel(); } catch { } });
        AdminResult result;
        try { result = await executor.RunAsync(request, new DirectProgress(p => Send(new(Progress: p))), cts.Token); }
        catch (OperationCanceledException) { result = new(false, "Cancelado."); }
        catch (Exception e) { result = new(false, e.Message); }
        Send(new(Result: result));
        try { pipe.WaitForPipeDrain(); } catch { }
        return result.Ok ? 0 : 1;
    }
}

/// <summary>Progresso entregue na hora e em ordem (Progress&lt;T&gt; usa outra thread quando não há interface).</summary>
public sealed class DirectProgress(Action<OpProgress> action) : IProgress<OpProgress>
{
    public void Report(OpProgress value) => action(value);
}
