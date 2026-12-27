using System.Text;
using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

public class MaintenanceTests
{
    static (MaintenanceService, SimulatedRunner) Service()
    {
        var r = new SimulatedRunner();
        return (new(r, new SimulatedRestorePoints(), () => [new("C:", 1, 1, true), new("D:", 1, 1, false), new("E:", 1, 1, null)]), r);
    }

    [Theory]
    [InlineData("C:", "defrag.exe C: /L /U")]
    [InlineData("D:", "defrag.exe D: /D /U")]
    [InlineData("E:", null)]
    [InlineData("Z:", null)]
    [InlineData("C: /D", null)]
    public async Task Trim_so_em_ssd_e_desfragmentacao_so_em_hd(string drive, string? expected)
    {
        var (m, r) = Service();
        var res = await m.HandleAdmin(new(AdminKind.Maintenance, Ids: [MaintenanceService.Optimize], Drive: drive), null, default);
        Assert.Equal(expected is not null, res.Ok);
        Assert.Equal(expected is null ? [] : [expected], r.Commands);
    }

    [Fact]
    public async Task So_aceita_tarefas_conhecidas()
    {
        var (m, r) = Service();
        Assert.False((await m.HandleAdmin(new(AdminKind.Maintenance, Ids: ["cmd /c del"]), null, default)).Ok);
        Assert.Empty(r.Commands);
        Assert.True((await m.HandleAdmin(new(AdminKind.Maintenance, Ids: [MaintenanceService.Sfc]), null, default)).Ok);
        Assert.Equal(["sfc.exe /scannow"], r.Commands);
    }

    [Fact]
    public async Task Verificacao_pode_ser_cancelada_mas_reparo_nao_e_interrompido()
    {
        var (m, _) = Service();
        var cancelled = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => m.HandleAdmin(new(AdminKind.Maintenance, Ids: [MaintenanceService.DismScan]), null, cancelled));
        Assert.True((await m.HandleAdmin(new(AdminKind.Maintenance, Ids: [MaintenanceService.DismRestore]), null, cancelled)).Ok);
    }

    [Theory]
    [InlineData("[=====      20.5%      ]", 0.205)]
    [InlineData("Verificação 45% concluída.", 0.45)]
    [InlineData("20,5 %", 0.205)]
    public void Le_porcentagem(string line, double v) => Assert.Equal(v, MaintenanceService.ParsePercent(line)!.Value, 3);

    [Fact]
    public async Task Executor_real_le_saida_e_codigo_de_um_comando_inofensivo()
    {
        var lines = new List<string>();
        var (exit, all) = await new CommandRunner().RunAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c echo ola& exit 3", Encoding.ASCII, lines.Add, default);
        Assert.Equal(3, exit);
        Assert.Equal(["ola"], all);
    }
}
