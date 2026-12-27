using System.Diagnostics;
using System.Runtime.InteropServices;

namespace xXDyballaXx.Core;

public sealed record RunningApp(string Name, string Title, string Path, long Memory, int Count);
public sealed record ClosedApp(string Title, string Path, string? StoreId);

public interface IProcessControl
{
    IReadOnlyList<RunningApp> List();
    /// <summary>Devolve os dados para reabrir, ou nulo se o programa não fechou.</summary>
    Task<ClosedApp?> CloseAsync(RunningApp app, bool force);
    void Reopen(ClosedApp app);
    bool IsRunning(string processName);
}

public static class GameRules
{
    // Fechar estes atrapalharia o jogo, os drivers, a segurança ou o próprio Windows.
    static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        "xXDyballaXx", "explorer", "dwm", "sihost", "ctfmon", "taskhostw", "SecurityHealthSystray", "MsMpEng", "msedgewebview2",
        "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "RiotClientServices", "vgc", "vgtray", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService",
        "RadeonSoftware", "AMDRSServ", "AMDRSSrcExt", "cncmd", "atieclxx", "nvcontainer", "NVIDIA Overlay", "nvidia share", "sunshine",
    };
    public static bool CanClose(string name, string path, string windowsDir) =>
        !Blocked.Contains(name) && !path.StartsWith(windowsDir + "\\", StringComparison.OrdinalIgnoreCase) && !path.Contains(@"\Windows Defender", StringComparison.OrdinalIgnoreCase);
}

public sealed class WindowsProcessControl : IProcessControl
{
    readonly string _windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public IReadOnlyList<RunningApp> List()
    {
        using var me = Process.GetCurrentProcess();
        var list = new List<(string Name, string Title, string Path, long Mem)>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.SessionId != me.SessionId || p.Id == me.Id || p.MainModule?.FileName is not { } path || !GameRules.CanClose(p.ProcessName, path, _windows)) continue;
                    var desc = FileVersionInfo.GetVersionInfo(path).FileDescription;
                    list.Add((p.ProcessName, string.IsNullOrWhiteSpace(desc) ? p.ProcessName : desc, path, p.WorkingSet64));
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { /* protegido, de outro usuário ou já fechou */ }
        return [.. list.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => new RunningApp(g.First().Name, g.First().Title, g.Key, g.Sum(x => x.Mem), g.Count())).OrderByDescending(a => a.Memory)];
    }

    static List<Process> Find(RunningApp app)
    {
        var found = new List<Process>();
        foreach (var p in Process.GetProcessesByName(app.Name))
            try { if (string.Equals(p.MainModule?.FileName, app.Path, StringComparison.OrdinalIgnoreCase)) found.Add(p); else p.Dispose(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { p.Dispose(); }
        return found;
    }

    public async Task<ClosedApp?> CloseAsync(RunningApp app, bool force)
    {
        if (!GameRules.CanClose(app.Name, app.Path, _windows)) return null;
        var procs = Find(app);
        if (procs.Count == 0) return null;
        var closed = new ClosedApp(app.Title, app.Path, procs.Select(StoreId).FirstOrDefault(i => i is not null));
        foreach (var p in procs) using (p) try { p.CloseMainWindow(); } catch (InvalidOperationException) { }
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(250);
            if (!Any(app)) return closed;
        }
        if (!force) return null;
        foreach (var p in Find(app)) using (p) try { p.Kill(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        await Task.Delay(500);
        return Any(app) ? null : closed;
    }

    static bool Any(RunningApp app) { var l = Find(app); l.ForEach(p => p.Dispose()); return l.Count > 0; }

    static string? StoreId(Process p)
    {
        try
        {
            uint len = 256; var buf = new char[len];
            return GetApplicationUserModelId(p.Handle, ref len, buf) == 0 && len > 1 ? new string(buf, 0, (int)len - 1) : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    public void Reopen(ClosedApp app)
    {
        var info = app.StoreId is { } id
            ? new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + id)
            : new ProcessStartInfo(app.Path) { WorkingDirectory = Path.GetDirectoryName(app.Path)! };
        info.UseShellExecute = true;
        using var p = Process.Start(info);
    }

    public bool IsRunning(string processName)
    {
        var l = Process.GetProcessesByName(processName);
        foreach (var p in l) p.Dispose();
        return l.Length > 0;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(nint process, ref uint length, [Out] char[] id);
}

public sealed class SimulatedProcessControl(IProcessControl source) : IProcessControl
{
    readonly HashSet<string> _closed = [];
    public IReadOnlyList<RunningApp> List() => [.. source.List().Where(a => !_closed.Contains(a.Path))];
    public Task<ClosedApp?> CloseAsync(RunningApp app, bool force) { _closed.Add(app.Path); return Task.FromResult<ClosedApp?>(new(app.Title, app.Path, null)); }
    public void Reopen(ClosedApp app) => _closed.Remove(app.Path);
    public bool IsRunning(string processName) => source.IsRunning(processName);
}

public sealed class GameSession
{
    public string Game { get; set; } = "";
    public List<Guid> Entries { get; set; } = [];
    public List<ClosedApp> Closed { get; set; } = [];
}
public sealed class GamePreferences { public string? GamePath { get; set; } public List<string> Close { get; set; } = []; }

public sealed class GameModeService(HistoryService history, IRegistryStore registry, ISystemControls system, IProcessControl processes, string? sessionPath, string? preferencesPath, TimeSpan? poll = null)
{
    readonly JsonFile<GameSession> _file = new(sessionPath);
    readonly JsonFile<GamePreferences> _prefs = new(preferencesPath);
    readonly TimeSpan _poll = poll ?? TimeSpan.FromSeconds(2);
    public GameSession? Active { get; private set; }

    public GamePreferences LoadPreferences() => _prefs.Load();
    public void SavePreferences(GamePreferences p) => _prefs.Save(p);

    /// <summary>Ajustes temporários. Nenhum exige administrador; o que já está certo fica de fora.</summary>
    public IReadOnlyList<PlannedChange> Profile()
    {
        const string cat = "Modo Jogo";
        var list = new List<PlannedChange>();
        var plans = system.PowerPlans();
        var active = plans.FirstOrDefault(p => p.Id == system.ActivePlan());
        bool fast = active is not null && (active.Id == SimulatedSystemControls.High || active.Name.Contains("Máximo", StringComparison.OrdinalIgnoreCase) || active.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase));
        if (active is not null && !fast && plans.FirstOrDefault(p => p.Id == SimulatedSystemControls.High) is { } high)
            list.Add(new(cat, $"Plano de energia: {active.Name} → {high.Name}", [SettingChange.Plan(active.Id, high.Id)]));
        var tweaks = TweakCatalog.Performance(registry, system).ToDictionary(t => t.Id);
        foreach (var (id, on) in new[] { ("game-mode", true), ("background-recording", false), ("transparency", false) })
            if (tweaks[id].Read() is { Available: true } s && s.IsOn != on) list.Add(tweaks[id].PlanFor(on) with { Category = cat });
        return list;
    }

    public async Task<IReadOnlyList<string>> StartAsync(string game, IEnumerable<RunningApp> close, bool force)
    {
        if (Active is not null) throw new InvalidOperationException("O Modo Jogo já está ativo.");
        var notes = new List<string>();
        Active = new() { Game = game };
        _file.Save(Active); // se o app cair, a próxima abertura sabe o que restaurar
        var entries = await history.ExecuteAsync(Profile());
        Active.Entries = [.. entries.Where(e => e.CanUndo).Select(e => e.Id)];
        notes.AddRange(entries.Where(e => e.Status == EntryStatus.Failed).Select(e => $"{e.Description}: {e.Detail}"));
        _file.Save(Active);
        foreach (var a in close.Where(a => !a.Name.Equals(game, StringComparison.OrdinalIgnoreCase)))
        {
            if (await processes.CloseAsync(a, force) is { } c) { Active.Closed.Add(c); _file.Save(Active); }
            else notes.Add($"{a.Title} não fechou.");
        }
        history.AddInfo("Modo Jogo", $"Ativado para {game}", Active.Closed.Count == 0 ? "Nenhum programa fechado." : "Fechados: " + string.Join(", ", Active.Closed.Select(c => c.Title)));
        return notes;
    }

    /// <summary>Espera o jogo abrir e depois fechar. A ausência precisa se repetir, porque alguns jogos reiniciam ao abrir.</summary>
    public async Task WaitForExitAsync(Action<bool> gameRunning, CancellationToken ct)
    {
        var game = Active?.Game ?? throw new InvalidOperationException("O Modo Jogo não está ativo.");
        while (!processes.IsRunning(game)) await Task.Delay(_poll, ct);
        gameRunning(true);
        for (int missing = 0; missing < 5;)
        {
            await Task.Delay(_poll, ct);
            missing = processes.IsRunning(game) ? 0 : missing + 1;
        }
        gameRunning(false);
    }

    public bool HasInterruptedSession() => Active is null && sessionPath is not null && File.Exists(sessionPath);

    public async Task<IReadOnlyList<string>> RestoreAsync()
    {
        var s = Active ?? _file.Load();
        var notes = new List<string>();
        // Entradas do Modo Jogo ainda aplicadas também valem, caso o app tenha caído antes de anotá-las na sessão.
        foreach (var e in history.Entries.Where(e => e.CanUndo && e.Category == "Modo Jogo").Reverse().ToList())
            try { await history.UndoAsync(e); } catch (Exception ex) { notes.Add(ex.Message); }
        foreach (var c in s.Closed)
            try { processes.Reopen(c); }
            catch (Exception ex) { notes.Add($"{c.Title} não foi reaberto: {ex.Message}"); }
        history.AddInfo("Modo Jogo", "Encerrado", notes.Count == 0 ? "Tudo restaurado." : string.Join(" ", notes));
        Active = null;
        _file.Delete();
        return notes;
    }
}
