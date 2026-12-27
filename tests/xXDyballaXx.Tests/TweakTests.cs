using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

public class TweakTests
{
    static IEnumerable<OptionDef> All(Fake f) => TweakCatalog.Performance(f.Registry, f.System).Concat(TweakCatalog.Privacy(f.Registry));

    [Fact]
    public async Task Cada_ajuste_liga_desliga_e_volta_exatamente_ao_original()
    {
        var f = new Fake();
        foreach (var o in All(f))
        {
            var before = o.Read();
            Assert.True(before.Available, o.Id);
            var r = await f.History.ExecuteAsync([o.PlanFor(!before.IsOn)]);
            Assert.True(r[0].Status == EntryStatus.Applied, $"{o.Id}: {r[0].Detail}");
            Assert.True(o.Read().IsOn != before.IsOn, o.Id);
            await f.History.UndoAsync(r[0]);
            Assert.Equal(before, o.Read());
            Assert.All(r[0].Changes.Where(c => c.Target == ChangeTarget.Registry), c => Assert.Null(f.Registry.Get(c.Hive, c.Path, c.Name)));
        }
    }

    [Fact]
    public async Task Aplicar_varios_e_desfazer_tudo_restaura_o_estado_inicial()
    {
        var f = new Fake();
        var before = All(f).ToDictionary(o => o.Id, o => o.Read());
        await f.History.ExecuteAsync(All(f).Select(o => o.PlanFor(!before[o.Id].IsOn)));
        Assert.Equal(1, f.Admin.Calls); // um só pedido de administrador
        await f.History.UndoAllAsync();
        Assert.All(All(f), o => Assert.Equal(before[o.Id], o.Read()));
    }

    [Fact]
    public void So_recomenda_risco_baixo_e_todos_tem_explicacao()
    {
        var f = new Fake();
        Assert.All(All(f).Where(o => o.Recommended is not null), o => Assert.Equal(Risk.Low, o.Risk));
        Assert.All(All(f), o => Assert.True(o.What.Length > 10 && o.Gain.StartsWith("Ganho esperado"), o.Id));
        Assert.Equal(All(f).Count(), All(f).Select(o => o.Id).Distinct().Count());
    }

    [Fact]
    public void Tudo_que_pede_admin_esta_na_lista_permitida_e_nada_toca_na_seguranca()
    {
        var f = new Fake();
        var changes = All(f).SelectMany(o => new[] { true, false }.SelectMany(o.Plan)).ToList();
        Assert.All(changes.Where(c => c.RequiresAdmin), c => Assert.True(AdminPolicy.IsAllowed(c), c.Name));
        string[] forbidden = ["Defender", "Firewall", "WindowsUpdate", "EnableLUA", "PagingFiles", "DeviceGuard", "HypervisorEnforced"];
        Assert.All(changes, c => Assert.DoesNotContain(forbidden, x => (c.Path + c.Name).Contains(x, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Valor_de_tipo_inesperado_bloqueia_o_ajuste()
    {
        var f = new Fake();
        f.Registry.Set(RegHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", RegValue.Text("x"));
        Assert.False(All(f).Single(o => o.Id == "game-mode").Read().Available);
    }
}
