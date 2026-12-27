using System.IO.Pipes;
using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

/// <summary>Pasta temporária falsa, apagada ao fim do teste.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateDirectory(System.IO.Path.Combine(AppContext.BaseDirectory, "tmp", Guid.NewGuid().ToString("N"))).FullName;
    public string File(string rel, int size = 10, int ageHours = 48)
    {
        var p = System.IO.Path.Combine(Path, rel);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, new byte[size]);
        System.IO.File.SetLastWriteTime(p, DateTime.Now.AddHours(-ageHours));
        return p;
    }
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public sealed class Fake
{
    public SimulatedRegistry Registry { get; } = new();
    public SimulatedSystemControls System { get; } = new();
    public CountingAdmin Admin { get; }
    public ChangeApplier Applier { get; }
    public HistoryService History { get; }
    public Fake(string? file = null)
    {
        Admin = new(new AdminExecutor(Registry));
        Applier = new(Registry, System, Admin);
        History = new(Applier, file);
    }
}

public sealed class CountingAdmin(IAdminGateway inner) : IAdminGateway
{
    public int Calls; public bool Refuse;
    public Task<AdminResult> RunAsync(AdminRequest r, IProgress<OpProgress>? p = null, CancellationToken ct = default)
    {
        Calls++;
        return Refuse ? Task.FromResult(new AdminResult(false, "Recusado")) : inner.RunAsync(r, p, ct);
    }
}

public class HistoryTests
{
    static SettingChange User(string name, int v) => SettingChange.Reg(RegHive.CurrentUser, "Software\\T", name, null, RegValue.DWord(v));
    static SettingChange Machine(int v) => SettingChange.Reg(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode", null, RegValue.DWord(v));

    [Fact]
    public async Task Desfazer_restaura_valor_original_e_valor_inexistente()
    {
        var f = new Fake();
        f.Registry.Set(RegHive.CurrentUser, "Software\\T", "a", RegValue.DWord(7));
        var r = await f.History.ExecuteAsync([new("c", "d", [User("a", 1), User("b", 1)])]);
        Assert.Equal(EntryStatus.Applied, r[0].Status);
        await f.History.UndoAsync(r[0]);
        Assert.Equal(7, f.Registry.Get(RegHive.CurrentUser, "Software\\T", "a")!.AsInt());
        Assert.Null(f.Registry.Get(RegHive.CurrentUser, "Software\\T", "b"));
        Assert.Equal(EntryStatus.Undone, r[0].Status);
    }

    [Fact]
    public async Task Desfazer_tudo_volta_ao_valor_mais_antigo_com_um_so_pedido_de_admin()
    {
        var f = new Fake();
        f.Registry.Set(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode", RegValue.DWord(1));
        await f.History.ExecuteAsync([new("c", "1", [Machine(2)])]);
        await f.History.ExecuteAsync([new("c", "2", [Machine(3)]), new("c", "3", [User("a", 1)])]);
        f.Admin.Calls = 0;
        await f.History.UndoAllAsync();
        Assert.Equal(1, f.Admin.Calls);
        Assert.Equal(1, f.Registry.Get(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode")!.AsInt());
        Assert.All(f.History.Entries, e => Assert.Equal(EntryStatus.Undone, e.Status));
    }

    [Fact]
    public async Task Nao_desfaz_mudanca_antiga_antes_da_mais_nova()
    {
        var f = new Fake();
        var a = await f.History.ExecuteAsync([new("c", "1", [User("a", 1)])]);
        await f.History.ExecuteAsync([new("c", "2", [User("a", 2)])]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.History.UndoAsync(a[0]));
        Assert.Equal(2, f.Registry.Get(RegHive.CurrentUser, "Software\\T", "a")!.AsInt());
    }

    [Fact]
    public async Task Recusar_admin_nao_altera_nada()
    {
        var f = new Fake(); f.Admin.Refuse = true;
        var r = await f.History.ExecuteAsync([new("c", "1", [User("a", 1), Machine(2)])]);
        Assert.Equal(EntryStatus.Failed, r[0].Status);
        Assert.False(r[0].CanUndo);
        Assert.Null(f.Registry.Get(RegHive.CurrentUser, "Software\\T", "a"));
    }

    [Fact]
    public async Task Historico_sobrevive_ao_reinicio_e_arquivo_corrompido_e_preservado()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "h.json");
        var f = new Fake(file);
        await f.History.ExecuteAsync([new("c", "d", [SettingChange.Plan("", SimulatedSystemControls.High)])]);
        var again = new HistoryService(f.Applier, file);
        await again.UndoAllAsync();
        Assert.Equal(SimulatedSystemControls.Balanced, f.System.ActivePlan());
        File.WriteAllText(file, "{lixo");
        Assert.Empty(new HistoryService(f.Applier, file).Entries);
        Assert.True(File.Exists(file + ".corrompido"));
    }

    [Theory]
    [InlineData(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1, false)]
    [InlineData(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 0, false)]
    [InlineData(RegHive.CurrentUser, AdminPolicy.GraphicsDrivers, "HwSchMode", 2, false)]
    [InlineData(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode", 99, false)]
    [InlineData(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode", 2, true)]
    public void Processo_admin_so_aceita_lista_permitida(RegHive h, string path, string name, int v, bool ok) =>
        Assert.Equal(ok, AdminPolicy.IsAllowed(SettingChange.Reg(h, path, name, null, RegValue.DWord(v))));

    [Fact]
    public void Processo_admin_protege_a_seguranca_do_windows_na_inicializacao()
    {
        var bytes = RegValue.Binary(new byte[12]);
        Assert.False(AdminPolicy.IsAllowed(SettingChange.Reg(RegHive.LocalMachine, AdminPolicy.Approved + "Run", "SecurityHealth", null, bytes)));
        Assert.True(AdminPolicy.IsAllowed(SettingChange.Reg(RegHive.LocalMachine, AdminPolicy.Approved + "Run", "OutroApp", null, bytes)));
        Assert.False(AdminPolicy.IsAllowed(SettingChange.Reg(RegHive.LocalMachine, AdminPolicy.Approved + "Run", "OutroApp", null, RegValue.Binary(new byte[5]))));
    }

    [Fact]
    public async Task Canal_do_processo_auxiliar_entrega_o_resultado()
    {
        var name = "teste-" + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var reg = new SimulatedRegistry();
        var helper = AdminHelper.RunAsync(name, new AdminExecutor(reg));
        await server.WaitForConnectionAsync();
        var w = new StreamWriter(server) { AutoFlush = true };
        await w.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new AdminRequest(AdminKind.Registry, [Machine(2)])));
        var line = await new StreamReader(server).ReadLineAsync();
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<PipeMessage>(line!)!.Result!.Ok);
        Assert.Equal(0, await helper);
        Assert.Equal(2, reg.Get(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode")!.AsInt());
    }
}
