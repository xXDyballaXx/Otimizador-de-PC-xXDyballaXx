using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

public class StartupTests
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static StartupService Service(Fake f, TempFolder t) => new(f.Registry, Path.Combine(t.Path, "ini"), Path.Combine(t.Path, "comum"));

    [Fact]
    public async Task Desativar_preserva_a_entrada_e_desfazer_reativa()
    {
        using var t = new TempFolder(); var f = new Fake();
        f.Registry.Set(RegHive.CurrentUser, Run, "Steam", RegValue.Text(@"C:\steam.exe"));
        var item = Service(f, t).List().Single();
        Assert.True(item.Read().IsOn); // sem registro de aprovação = ativado
        var r = await f.History.ExecuteAsync([item.PlanFor(false)]);
        Assert.False(item.Read().IsOn);
        Assert.Equal(@"C:\steam.exe", f.Registry.Get(RegHive.CurrentUser, Run, "Steam")!.Data);
        Assert.Equal(12, f.Registry.Get(RegHive.CurrentUser, AdminPolicy.Approved + "Run", "Steam")!.AsBytes()!.Length);
        await f.History.UndoAsync(r[0]);
        Assert.True(item.Read().IsOn);
        Assert.Null(f.Registry.Get(RegHive.CurrentUser, AdminPolicy.Approved + "Run", "Steam"));
    }

    [Fact]
    public async Task Item_de_todos_os_usuarios_usa_administrador_e_seguranca_fica_travada()
    {
        using var t = new TempFolder(); var f = new Fake();
        f.Registry.Set(RegHive.LocalMachine, Run, "App", RegValue.Text("a.exe"));
        f.Registry.Set(RegHive.LocalMachine, Run, "SecurityHealth", RegValue.Text("s.exe"));
        var list = Service(f, t).List();
        Assert.False(list.Single(i => i.Title == "SecurityHealth").Read().Available);
        var r = await f.History.ExecuteAsync([list.Single(i => i.Title == "App").PlanFor(false)]);
        Assert.Equal(EntryStatus.Applied, r[0].Status);
        Assert.Equal(1, f.Admin.Calls);
        r = await f.History.ExecuteAsync([list.Single(i => i.Title == "SecurityHealth").PlanFor(false)]);
        Assert.Equal(EntryStatus.Failed, r[0].Status);
    }

    [Fact]
    public void Le_pasta_inicializar_e_aplicativos_da_loja()
    {
        using var t = new TempFolder(); var f = new Fake();
        t.File(@"ini\Discord.lnk"); t.File(@"ini\desktop.ini");
        const string pkg = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\SpotifyAB.SpotifyMusic_x\Spotify";
        f.Registry.Set(RegHive.CurrentUser, pkg, "State", RegValue.DWord(2));
        var list = Service(f, t).List();
        Assert.Equal(["Discord", "SpotifyMusic"], list.Select(i => i.Title));
        Assert.Equal(2, Service(f, t).CountEnabled());
        Assert.Equal(1, list[1].Plan(false)[0].New!.AsInt());
    }
}
