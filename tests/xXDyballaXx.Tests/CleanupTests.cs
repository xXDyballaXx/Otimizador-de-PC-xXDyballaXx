using System.Diagnostics;
using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

public sealed class FakeBin : IRecycleBin
{
    public int Emptied;
    public CleanSize Query() => new(100, 2);
    public void Empty() => Emptied++;
}

public class CleanupTests
{
    static KnownFolders Folders(TempFolder t) => new(Path.Combine(t.Path, "Local"), Path.Combine(t.Path, "ProgramData"), Path.Combine(t.Path, "Windows"));
    static CleanupEngine Engine(TempFolder t, bool simulate = false, bool running = false, FakeBin? bin = null) => new(Folders(t), bin ?? new(), simulate, _ => running);
    static CleanTarget Target(CleanupEngine e, string id) => e.Targets().Single(x => x.Id == id);
    static void Junction(string link, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link));
    }

    [Fact]
    public void Apaga_antigos_mantem_recentes_e_a_pasta_raiz()
    {
        using var t = new TempFolder();
        var old = t.File(@"Local\Temp\a\velho.tmp", 1000);
        File.SetCreationTime(old, DateTime.Now.AddDays(-3));
        var recent = t.File(@"Local\Temp\novo.tmp", 10, 0);
        var e = Engine(t);
        Assert.Equal(1000, e.Measure(Target(e, "temp-user")).Bytes);
        var r = e.Clean(Target(e, "temp-user"), null, default);
        Assert.Equal((1000L, 1), (r.Bytes, r.Files));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
    }

    [Fact]
    public void Nao_segue_junction_dentro_da_pasta()
    {
        using var t = new TempFolder();
        var personal = t.File(@"Documentos\foto.jpg");
        t.File(@"Local\CrashDumps\x.dmp");
        Junction(Path.Combine(t.Path, @"Local\CrashDumps\link"), Path.Combine(t.Path, "Documentos"));
        var e = Engine(t);
        Assert.Equal(1, e.Clean(Target(e, "wer-user"), null, default).Files);
        Assert.True(File.Exists(personal));
        Assert.True(Directory.Exists(Path.Combine(t.Path, @"Local\CrashDumps\link")));
    }

    [Fact]
    public void Recusa_pasta_raiz_que_e_junction_ou_passa_por_uma()
    {
        using var t = new TempFolder();
        var a = t.File(@"Documentos\foto.jpg");
        var b = t.File(@"Outro\DxCache\b.bin");
        Junction(Path.Combine(t.Path, @"Local\D3DSCache"), Path.Combine(t.Path, "Documentos"));
        Junction(Path.Combine(t.Path, @"Local\AMD"), Path.Combine(t.Path, "Outro"));
        var e = Engine(t);
        Assert.Equal(0, e.Clean(Target(e, "shaders"), null, default).Files);
        Assert.True(File.Exists(a) && File.Exists(b));
        Assert.False(SafeDelete.Try(Path.Combine(t.Path, @"Local\AMD\DxCache\b.bin"), false));
        Assert.True(File.Exists(b));
    }

    [Fact]
    public void Ignora_arquivo_em_uso()
    {
        using var t = new TempFolder();
        var f = t.File(@"Local\CrashDumps\uso.dmp");
        using (File.Open(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var e = Engine(t);
            var r = e.Clean(Target(e, "wer-user"), null, default);
            Assert.Equal((0, 1), (r.Files, r.Skipped));
        }
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Navegador_limpa_so_cache_e_preserva_dados_pessoais()
    {
        using var t = new TempFolder();
        const string p = @"Local\BraveSoftware\Brave-Browser\User Data\Default\";
        var cache = t.File(p + @"Cache\Cache_Data\f_0001");
        string[] keep = [t.File(p + "Login Data"), t.File(p + "History"), t.File(p + @"Network\Cookies"), t.File(p + "Bookmarks"), t.File(@"Local\BraveSoftware\Brave-Browser\User Data\Local State")];
        var e = Engine(t);
        Assert.Equal(1, e.Clean(Target(e, "brave"), null, default).Files);
        Assert.False(File.Exists(cache));
        Assert.All(keep, k => Assert.True(File.Exists(k)));
        Assert.DoesNotContain(e.Targets(), x => x.Id == "chrome"); // não instalado
    }

    [Fact]
    public void Navegador_aberto_nao_e_limpo()
    {
        using var t = new TempFolder();
        var f = t.File(@"Local\Google\Chrome\User Data\Default\GPUCache\x");
        var e = Engine(t, running: true);
        Assert.Equal(0, e.Clean(Target(e, "chrome"), null, default).Files);
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Simulacao_conta_mas_nao_apaga_nada()
    {
        using var t = new TempFolder();
        var f = t.File(@"Local\CrashDumps\x.dmp", 500);
        var bin = new FakeBin();
        var e = Engine(t, simulate: true, bin: bin);
        Assert.Equal(500, e.Clean(Target(e, "wer-user"), null, default).Bytes);
        e.Clean(Target(e, "recycle-bin"), null, default);
        Assert.True(File.Exists(f));
        Assert.Equal(0, bin.Emptied);
    }

    [Fact]
    public void Miniaturas_apaga_so_os_arquivos_de_miniatura()
    {
        using var t = new TempFolder();
        var thumb = t.File(@"Local\Microsoft\Windows\Explorer\thumbcache_256.db");
        var other = t.File(@"Local\Microsoft\Windows\Explorer\outro.db");
        var e = Engine(t);
        e.Clean(Target(e, "thumbnails"), null, default);
        Assert.False(File.Exists(thumb));
        Assert.True(File.Exists(other));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("Microsoft", false)]
    [InlineData(@"Temp\..", false)]
    [InlineData(@"Google\Chrome\User Data\Default", false)]
    [InlineData(@"Google\Chrome\User Data\Default\Network", false)]
    [InlineData(@"Temp", true)]
    public void Lista_permitida_de_pastas(string rel, bool ok)
    {
        var f = new KnownFolders(@"C:\U\AppData\Local", @"C:\ProgramData", @"C:\Windows");
        Assert.Equal(ok, CleanCatalog.IsAllowedRoot(f, Path.Combine(f.LocalAppData, rel)));
        Assert.False(CleanCatalog.IsAllowedRoot(f, @"C:\U\Downloads"));
        Assert.False(CleanCatalog.IsAllowedRoot(f, @"C:\Windows"));
        Assert.False(CleanCatalog.IsAllowedRoot(f, @"C:\"));
    }

    [Fact]
    public void Todo_o_catalogo_esta_na_lista_permitida_e_shaders_vem_desmarcado()
    {
        using var t = new TempFolder();
        t.File(@"Local\Mozilla\Firefox\Profiles\abc.default\cache2\x"); t.File(@"Local\Microsoft\Edge\User Data\Profile 1\Code Cache\x");
        var e = Engine(t);
        Assert.All(e.Targets().SelectMany(x => x.Roots), r => Assert.True(CleanCatalog.IsAllowedRoot(Folders(t), r.Path)));
        Assert.False(Target(e, "shaders").Recommended);
        Assert.All(e.Targets().Where(x => x.Recommended), x => Assert.Equal(Risk.Low, x.Risk));
    }

    [Fact]
    public async Task Admin_recusa_item_que_nao_precisa_de_elevacao()
    {
        using var t = new TempFolder();
        var f = t.File(@"Local\CrashDumps\x.dmp");
        var r = await Engine(t).HandleAdmin(new(AdminKind.Clean, Ids: ["wer-user", @"C:\"]), null, default);
        Assert.False(r.Ok);
        Assert.True(File.Exists(f));
    }

    [Fact]
    public void Cancelar_interrompe_a_limpeza()
    {
        using var t = new TempFolder();
        var f = t.File(@"Local\CrashDumps\x.dmp");
        var e = Engine(t);
        Assert.Equal(0, e.Clean(Target(e, "wer-user"), null, new CancellationToken(true)).Files);
        Assert.True(File.Exists(f));
    }
}
