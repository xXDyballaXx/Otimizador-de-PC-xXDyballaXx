using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

public class AppsTests
{
    [Theory]
    [InlineData("Microsoft.WindowsStore")]
    [InlineData("Microsoft.SecHealthUI")]
    [InlineData("Microsoft.DesktopAppInstaller")]
    [InlineData("AdvancedMicroDevicesInc-RSXCM")]
    [InlineData("Microsoft.HEVCVideoExtension")]
    [InlineData("Microsoft.VP9VideoExtensions")]
    public void Protege_loja_seguranca_drivers_e_componentes(string package) => Assert.Equal(AppCategory.Protected, AppRules.Classify(package, package, true, false).Item1);

    [Theory]
    [InlineData("AMD Software")]
    [InlineData("ViGEm Bus Driver")]
    [InlineData("Microsoft Visual C++ 2015-2019 Redistributable (x64)")]
    public void Protege_drivers_comuns(string name) => Assert.Equal(AppCategory.Protected, AppRules.Classify(name, "", false, false).Item1);

    [Fact]
    public void Qualquer_pacote_do_sistema_e_protegido_e_dispensavel_e_sugerido()
    {
        Assert.Equal(AppCategory.Protected, AppRules.Classify("x", "Microsoft.BingNews", true, true).Item1);
        Assert.Equal(AppCategory.Suggested, AppRules.Classify("x", "Microsoft.BingNews", true, false).Item1);
        Assert.Equal(AppCategory.Normal, AppRules.Classify("Spotify", "SpotifyAB.SpotifyMusic", true, false).Item1);
    }

    [Theory]
    [InlineData("\"C:\\Pasta X\\un.exe\" /S /x", @"C:\Pasta X\un.exe", "/S /x")]
    [InlineData(@"C:\Pasta X\un.exe /S", @"C:\Pasta X\un.exe", "/S")]
    [InlineData(@"C:\un.exe", @"C:\un.exe", "")]
    public void Separa_comando_de_desinstalacao(string cmd, string file, string args) => Assert.Equal((file, args), AppRules.ParseUninstall(cmd));

    [Fact]
    public void Msi_sempre_vira_remocao_e_comando_estranho_e_recusado()
    {
        var r = AppRules.ParseUninstall("MsiExec.exe /I{12345678-1234-1234-1234-123456789012}")!.Value;
        Assert.EndsWith("msiexec.exe", r.File);
        Assert.Equal("/X{12345678-1234-1234-1234-123456789012}", r.Args);
        Assert.Null(AppRules.ParseUninstall("cmd /c del x"));
        Assert.Null(AppRules.ParseUninstall("un.exe /S"));
        Assert.Null(AppRules.ParseUninstall(null));
    }

    [Fact]
    public void Lista_programas_do_registro_simulado_sem_componentes_ocultos()
    {
        var reg = new SimulatedRegistry();
        const string root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";
        void Add(string key, string name, string cmd, bool hidden = false)
        {
            reg.Set(RegHive.LocalMachine, root + key, "DisplayName", RegValue.Text(name));
            reg.Set(RegHive.LocalMachine, root + key, "UninstallString", RegValue.Text(cmd));
            if (hidden) reg.Set(RegHive.LocalMachine, root + key, "SystemComponent", RegValue.DWord(1));
        }
        Add("a", "Jogo", @"C:\jogo\un.exe"); Add("b", "Oculto", @"C:\x.exe", true); Add("c", "Sem desinstalador", "lixo");
        var list = new WindowsAppManager(reg).Desktop().ToList();
        Assert.Equal(2, list.Count);
        Assert.Equal(AppCategory.Normal, list.Single(a => a.Name == "Jogo").Category);
        Assert.Equal(AppCategory.Protected, list.Single(a => a.Name == "Sem desinstalador").Category);
    }

    [Fact]
    public async Task Protegido_nunca_e_removido()
    {
        var app = new AppEntry("k", "Loja", "", "", null, true, AppCategory.Protected, "");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new WindowsAppManager(new SimulatedRegistry()).RemoveAsync(app, null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SimulatedAppManager(() => [app]).RemoveAsync(app, null, default));
    }

    [Fact]
    public async Task Simulacao_remove_so_da_lista()
    {
        var app = new AppEntry("k", "Jogo", "", "", null, false, AppCategory.Normal, "");
        var m = new SimulatedAppManager(() => [app]);
        await m.RemoveAsync(app, null, default);
        Assert.Empty(m.List());
    }
}
