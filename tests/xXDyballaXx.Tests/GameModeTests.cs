using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

public sealed class FakeProcesses : IProcessControl
{
    public List<string> Closed = [], Reopened = [];
    public volatile bool GameOn;
    public HashSet<string> Stubborn = [];
    public IReadOnlyList<RunningApp> List() => [];
    public Task<ClosedApp?> CloseAsync(RunningApp a, bool force)
    {
        if (Stubborn.Contains(a.Name) && !force) return Task.FromResult<ClosedApp?>(null);
        Closed.Add(a.Name);
        return Task.FromResult<ClosedApp?>(new(a.Title, a.Path, null));
    }
    public void Reopen(ClosedApp a) => Reopened.Add(a.Title);
    public bool IsRunning(string n) => GameOn;
}

public class GameModeTests
{
    static RunningApp App(string n) => new(n, n, $@"C:\{n}.exe", 1, 1);
    static GameModeService Service(Fake f, FakeProcesses p, string? file = null) => new(f.History, f.Registry, f.System, p, file, null, TimeSpan.FromMilliseconds(10));

    [Fact]
    public async Task Ciclo_completo_aplica_espera_o_jogo_e_restaura_tudo()
    {
        var f = new Fake(); var p = new FakeProcesses(); var g = Service(f, p);
        await g.StartAsync("jogo", [App("brave"), App("jogo")], false);
        Assert.Equal(["brave"], p.Closed); // nunca fecha o próprio jogo
        Assert.Equal(SimulatedSystemControls.High, f.System.ActivePlan());
        Assert.Equal(0, f.Admin.Calls);
        var wait = g.WaitForExitAsync(_ => { }, default);
        await Task.Delay(60);
        Assert.False(wait.IsCompleted); // jogo ainda não abriu
        p.GameOn = true; await Task.Delay(100);
        Assert.False(wait.IsCompleted);
        p.GameOn = false;
        await wait.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(await g.RestoreAsync());
        Assert.Equal(SimulatedSystemControls.Balanced, f.System.ActivePlan());
        Assert.Equal(["brave"], p.Reopened);
        Assert.DoesNotContain(f.History.Entries, e => e.CanUndo);
    }

    [Fact]
    public async Task Sessao_interrompida_e_restaurada_na_proxima_abertura()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "s.json");
        var f = new Fake(Path.Combine(t.Path, "h.json")); var p = new FakeProcesses();
        await Service(f, p, file).StartAsync("jogo", [App("spotify")], false);
        // Simula queda: serviços novos lendo os mesmos arquivos.
        var history = new HistoryService(f.Applier, Path.Combine(t.Path, "h.json"));
        var again = new GameModeService(history, f.Registry, f.System, p, file, null);
        Assert.True(again.HasInterruptedSession());
        await again.RestoreAsync();
        Assert.Equal(SimulatedSystemControls.Balanced, f.System.ActivePlan());
        Assert.Equal(["spotify"], p.Reopened);
        Assert.False(again.HasInterruptedSession());
    }

    [Fact]
    public async Task Programa_que_nao_fecha_e_avisado_e_nao_e_reaberto()
    {
        var f = new Fake(); var p = new FakeProcesses { Stubborn = ["word"] }; var g = Service(f, p);
        Assert.Contains(await g.StartAsync("jogo", [App("word")], false), n => n.Contains("word"));
        await g.RestoreAsync();
        Assert.Empty(p.Reopened);
    }

    [Theory]
    [InlineData("explorer", @"C:\Windows\explorer.exe", false)]
    [InlineData("qualquer", @"C:\Windows\System32\qualquer.exe", false)]
    [InlineData("steam", @"C:\Steam\steam.exe", false)]
    [InlineData("vgtray", @"C:\Riot\vgtray.exe", false)]
    [InlineData("brave", @"C:\Program Files\Brave\brave.exe", true)]
    public void So_oferece_fechar_programas_comuns(string n, string path, bool ok) => Assert.Equal(ok, GameRules.CanClose(n, path, @"C:\Windows"));
}
