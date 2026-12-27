using System.Text.Json;
using System.Text.Json.Serialization;

namespace xXDyballaXx.Core;

public enum ChangeTarget { Registry, PowerPlan, Animations }

/// <summary>Uma alteração com o valor original guardado. Old/New nulos significam "valor não existe".</summary>
public sealed record SettingChange(ChangeTarget Target, RegHive Hive, string Path, string Name, RegValue? Old, RegValue? New)
{
    [JsonIgnore] public bool RequiresAdmin => Target == ChangeTarget.Registry && Hive == RegHive.LocalMachine;
    [JsonIgnore] public string Key => $"{Target}|{Hive}|{Path}|{Name}".ToUpperInvariant();
    public static SettingChange Reg(RegHive h, string path, string name, RegValue? old, RegValue? @new) => new(ChangeTarget.Registry, h, path, name, old, @new);
    public static SettingChange Plan(string old, string @new) => new(ChangeTarget.PowerPlan, RegHive.CurrentUser, "", "", RegValue.Text(old), RegValue.Text(@new));
    public static SettingChange Anim(bool old, bool @new) => new(ChangeTarget.Animations, RegHive.CurrentUser, "", "", RegValue.DWord(old ? 1 : 0), RegValue.DWord(@new ? 1 : 0));
}

public enum EntryStatus { Pending, Applied, Undone, Failed, Info }

public sealed class HistoryEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTime When { get; init; } = DateTime.Now;
    public string Category { get; init; } = "";
    public string Description { get; init; } = "";
    public string Detail { get; set; } = "";
    public List<SettingChange> Changes { get; init; } = [];
    public EntryStatus Status { get; set; }
    // "Pending" sobra se o app fechar no meio: continua podendo ser desfeito.
    [JsonIgnore] public bool CanUndo => Changes.Count > 0 && Status is EntryStatus.Applied or EntryStatus.Pending;
}

/// <summary>Arquivo JSON com gravação atômica; se estiver corrompido, guarda uma cópia em vez de apagar.</summary>
public sealed class JsonFile<T>(string? path) where T : class, new()
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public T Load()
    {
        if (path is null || !File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new(); }
        catch (JsonException) { File.Copy(path, path + ".corrompido", true); return new(); }
    }
    public void Save(T value)
    {
        if (path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Options));
        File.Move(path + ".tmp", path, true);
    }
    public void Delete() { if (path is not null) File.Delete(path); }
}

public sealed class ChangeApplier(IRegistryStore registry, ISystemControls system, IAdminGateway admin)
{
    public RegValue? Read(SettingChange c) => c.Target switch
    {
        ChangeTarget.PowerPlan => RegValue.Text(system.ActivePlan()),
        ChangeTarget.Animations => RegValue.DWord(system.AnimationsEnabled() ? 1 : 0),
        _ => registry.Get(c.Hive, c.Path, c.Name)
    };

    void WriteUser(SettingChange c)
    {
        switch (c.Target)
        {
            case ChangeTarget.PowerPlan: system.SetActivePlan(c.New!.Data); break;
            case ChangeTarget.Animations: system.SetAnimations(c.New!.AsInt() == 1); break;
            default:
                if (c.New is null) registry.Delete(c.Hive, c.Path, c.Name); else registry.Set(c.Hive, c.Path, c.Name, c.New);
                break;
        }
    }

    /// <summary>Aplica primeiro o que exige administrador, para uma recusa no UAC não deixar nada pela metade. Lança em caso de erro.</summary>
    public async Task ApplyAsync(IReadOnlyList<SettingChange> changes, CancellationToken ct = default)
    {
        var machine = changes.Where(c => c.RequiresAdmin).ToList();
        if (machine.Count > 0)
        {
            var r = await admin.RunAsync(new(AdminKind.Registry, machine), null, ct);
            if (!r.Ok) throw new InvalidOperationException(r.Message);
        }
        var user = changes.Where(c => !c.RequiresAdmin).ToList();
        var done = new Stack<SettingChange>();
        try
        {
            foreach (var c in user) { var before = Read(c); WriteUser(c); done.Push(c with { New = before }); }
        }
        catch
        {
            while (done.TryPop(out var d)) try { WriteUser(d); } catch { }
            throw;
        }
        if (user.Count > 0) system.NotifySettingsChanged();
        if (changes.FirstOrDefault(c => !Equals(Read(c), c.New)) is { } bad)
            throw new InvalidOperationException($"O Windows não manteve a alteração ({(bad.Name == "" ? bad.Target.ToString() : bad.Name)}).");
    }
}

public sealed record PlannedChange(string Category, string Description, List<SettingChange> Changes);

public sealed class HistoryService
{
    readonly ChangeApplier _applier;
    readonly JsonFile<List<HistoryEntry>> _file;
    readonly List<HistoryEntry> _entries;
    readonly SemaphoreSlim _gate = new(1, 1);
    public event Action? Changed;

    public HistoryService(ChangeApplier applier, string? path)
    {
        _applier = applier;
        _file = new(path);
        _entries = _file.Load();
    }

    public IReadOnlyList<HistoryEntry> Entries => _entries;
    void Save() { _file.Save(_entries); Changed?.Invoke(); }

    public void AddInfo(string category, string description, string detail = "")
    {
        _entries.Add(new() { Category = category, Description = description, Detail = detail, Status = EntryStatus.Info });
        Save();
    }

    /// <summary>Salva os valores originais em disco ANTES de alterar. Devolve as entradas com o resultado de cada uma.</summary>
    public async Task<IReadOnlyList<HistoryEntry>> ExecuteAsync(IEnumerable<PlannedChange> plan)
    {
        await _gate.WaitAsync();
        try
        {
            var batch = plan.Where(p => p.Changes.Count > 0)
                .Select(p => new HistoryEntry { Category = p.Category, Description = p.Description, Changes = [.. p.Changes.Select(c => c with { Old = _applier.Read(c) })] })
                .ToList();
            if (batch.Count == 0) return batch;
            _entries.AddRange(batch);
            Save();
            // Um único pedido de administrador para todas as mudanças que precisam dele.
            foreach (var group in batch.GroupBy(e => e.Changes.Any(c => c.RequiresAdmin)))
            {
                if (group.Key) await Apply([.. group]);
                else foreach (var e in group) await Apply([e]);
            }
            Save();
            return batch;
        }
        finally { _gate.Release(); }
    }

    async Task Apply(List<HistoryEntry> entries)
    {
        var changes = entries.SelectMany(e => e.Changes).ToList();
        try
        {
            await _applier.ApplyAsync(changes);
            entries.ForEach(e => e.Status = EntryStatus.Applied);
        }
        catch (Exception ex)
        {
            // Se algo chegou a mudar, mantém a entrada desfazível em vez de escondê-la como falha.
            foreach (var e in entries)
            {
                var touched = e.Changes.Any(c => !Equals(_applier.Read(c), c.Old));
                e.Status = touched ? EntryStatus.Applied : EntryStatus.Failed;
                e.Detail = (touched ? "Aplicado em parte: " : "") + ex.Message;
            }
        }
    }

    public Task UndoAsync(HistoryEntry entry) => UndoAsync([entry]);
    public Task UndoAllAsync() => UndoAsync(_entries.Where(e => e.CanUndo).ToList());

    async Task UndoAsync(IReadOnlyList<HistoryEntry> selected)
    {
        await _gate.WaitAsync();
        try
        {
            selected = [.. selected.Where(e => e.CanUndo)];
            if (selected.Count == 0) return;
            var changes = new Dictionary<string, SettingChange>();
            // Do mais novo ao mais antigo: vale o valor original do mais antigo.
            foreach (var e in _entries.AsEnumerable().Reverse())
                foreach (var c in e.Changes)
                {
                    if (selected.Contains(e)) changes[c.Key] = c with { Old = c.New, New = c.Old };
                    else if (e.CanUndo && selected.Any(s => _entries.IndexOf(s) < _entries.IndexOf(e) && s.Changes.Any(x => x.Key == c.Key)))
                        throw new InvalidOperationException($"Desfaça primeiro a mudança mais recente deste mesmo ajuste: \"{e.Description}\".");
                }
            await _applier.ApplyAsync([.. changes.Values]);
            foreach (var e in selected) { e.Status = EntryStatus.Undone; e.Detail = $"Desfeito em {DateTime.Now:dd/MM/yyyy HH:mm}"; }
            Save();
        }
        finally { _gate.Release(); }
    }
}
