using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace xXDyballaXx.Core;

public enum Risk { Low, Medium, High }

public sealed record KnownFolders(string LocalAppData, string ProgramData, string Windows)
{
    public static KnownFolders Real() => new(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.Windows));
}

public sealed record CleanRoot(string Path, string Pattern = "*", bool Recursive = true);

public sealed record CleanTarget(string Id, string Name, string What, string Gain, Risk Risk, bool Recommended, IReadOnlyList<CleanRoot> Roots)
{
    public bool NeedsAdmin { get; init; }
    public string? Process { get; init; }
    public int MinAgeHours { get; init; }
    public bool IsRecycleBin { get; init; }
}

/// <summary>Lista fechada do que pode ser limpo. Senhas, cookies, histórico e Downloads não aparecem em nenhum caminho.</summary>
public static class CleanCatalog
{
    public static IReadOnlyList<CleanTarget> Build(KnownFolders f)
    {
        string L(params string[] p) => Path.Combine([f.LocalAppData, .. p]);
        var list = new List<CleanTarget>
        {
            new("temp-user", "Arquivos temporários do usuário", "Sobras de programas e instaladores. Só apaga o que não é modificado há mais de 24 horas.",
                "Libera espaço em disco.", Risk.Low, true, [new(L("Temp"))]) { MinAgeHours = 24 },
            new("temp-windows", "Arquivos temporários do Windows", "Sobras de instalações e serviços do sistema com mais de 24 horas.",
                "Libera espaço em disco.", Risk.Low, true, [new(Path.Combine(f.Windows, "Temp"))]) { MinAgeHours = 24, NeedsAdmin = true },
        };
        Chromium("edge", "Microsoft Edge", "msedge", L("Microsoft", "Edge", "User Data"));
        Chromium("brave", "Brave", "brave", L("BraveSoftware", "Brave-Browser", "User Data"));
        Chromium("chrome", "Google Chrome", "chrome", L("Google", "Chrome", "User Data"));
        var ff = L("Mozilla", "Firefox", "Profiles");
        if (Directory.Exists(ff))
            list.Add(Browser("firefox", "Firefox", "firefox", [.. SubDirs(ff).Select(p => new CleanRoot(Path.Combine(p, "cache2")))]));
        list.AddRange(
        [
            new("windows-update", "Cache do Windows Update", "Instaladores de atualizações já baixados. Se houver uma atualização pendente, ela será baixada de novo.",
                "Libera espaço em disco.", Risk.Low, false, [new(Path.Combine(f.Windows, "SoftwareDistribution", "Download"))]) { NeedsAdmin = true },
            new("thumbnails", "Miniaturas", "Prévias de fotos e vídeos do Explorador. O Windows cria de novo quando você abre as pastas.",
                "Libera um pouco de espaço.", Risk.Low, false, [new(L("Microsoft", "Windows", "Explorer"), "thumbcache_*.db", false)]),
            new("wer-user", "Relatórios de erro do usuário", "Registros de programas que travaram.", "Libera espaço em disco.", Risk.Low, true,
                [new(L("Microsoft", "Windows", "WER", "ReportArchive")), new(L("Microsoft", "Windows", "WER", "ReportQueue")), new(L("CrashDumps"))]),
            new("wer-system", "Relatórios de erro do sistema", "Registros de falhas do Windows e de serviços.", "Libera espaço em disco.", Risk.Low, true,
                [new(Path.Combine(f.ProgramData, "Microsoft", "Windows", "WER", "ReportArchive")), new(Path.Combine(f.ProgramData, "Microsoft", "Windows", "WER", "ReportQueue"))]) { NeedsAdmin = true },
            new("recycle-bin", "Lixeira", "Apaga de vez os arquivos que você já jogou fora, em todos os discos. Confira a Lixeira antes.",
                "Libera espaço em disco.", Risk.Medium, false, []) { IsRecycleBin = true },
            new("shaders", "Cache de shaders", "Atenção: limpar pode causar travadinhas temporárias nos jogos até o cache ser refeito. Só vale a pena se houver falhas gráficas.",
                "Não melhora o desempenho.", Risk.Medium, false,
                [new(L("D3DSCache")), new(L("AMD", "DxCache")), new(L("AMD", "DxcCache")), new(L("AMD", "VkCache")), new(L("AMD", "GLCache")), new(L("NVIDIA", "DXCache")), new(L("NVIDIA", "GLCache"))]),
        ]);
        return list;

        void Chromium(string id, string name, string proc, string userData)
        {
            if (!Directory.Exists(userData)) return;
            var profiles = SubDirs(userData).Where(p => Path.GetFileName(p) is var n && (n == "Default" || n.StartsWith("Profile ", StringComparison.Ordinal)));
            list.Add(Browser(id, name, proc, [.. profiles.SelectMany(p => new[] { Path.Combine("Cache", "Cache_Data"), "Code Cache", "GPUCache" }.Select(c => new CleanRoot(Path.Combine(p, c))))]));
        }
        static CleanTarget Browser(string id, string name, string proc, IReadOnlyList<CleanRoot> roots) =>
            new(id, "Cache do " + name, "Cópias temporárias de páginas. Não apaga senhas, cookies nem histórico. Os sites podem demorar um pouco mais na primeira visita.",
                "Libera espaço em disco.", Risk.Low, false, roots) { Process = proc };
    }

    static IEnumerable<string> SubDirs(string p)
    {
        try { return new DirectoryInfo(p).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0).Select(d => d.FullName).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Segunda barreira: mesmo vindo do catálogo, a pasta precisa estar em um destes lugares.</summary>
    public static bool IsAllowedRoot(KnownFolders f, string path)
    {
        var full = Path.GetFullPath(path);
        string[] exact =
        [
            Path.Combine(f.Windows, "Temp"), Path.Combine(f.Windows, "SoftwareDistribution", "Download"),
            Path.Combine(f.ProgramData, "Microsoft", "Windows", "WER", "ReportArchive"), Path.Combine(f.ProgramData, "Microsoft", "Windows", "WER", "ReportQueue"),
            .. new[] { "Temp", "CrashDumps", "D3DSCache", @"AMD\DxCache", @"AMD\DxcCache", @"AMD\VkCache", @"AMD\GLCache", @"NVIDIA\DXCache", @"NVIDIA\GLCache",
                @"Microsoft\Windows\Explorer", @"Microsoft\Windows\WER\ReportArchive", @"Microsoft\Windows\WER\ReportQueue" }.Select(x => Path.Combine(f.LocalAppData, x))
        ];
        if (exact.Contains(full, StringComparer.OrdinalIgnoreCase)) return true;
        string[] browsers = [@"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data", @"Google\Chrome\User Data", @"Mozilla\Firefox\Profiles"];
        string[] caches = [@"\Cache\Cache_Data", @"\Code Cache", @"\GPUCache", @"\cache2"];
        return browsers.Any(b => full.StartsWith(Path.Combine(f.LocalAppData, b) + "\\", StringComparison.OrdinalIgnoreCase))
            && caches.Any(c => full.EndsWith(c, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Accessible falso = o Windows não deixou ler sem administrador.</summary>
public sealed record CleanSize(long Bytes, int Files, bool Accessible = true);
public sealed record CleanResult(long Bytes, int Files, int Skipped, string? Note = null);

public interface IRecycleBin { CleanSize Query(); void Empty(); }

public sealed class CleanupEngine(KnownFolders folders, IRecycleBin bin, bool simulate, Func<string, bool>? isRunning = null)
{
    readonly Func<string, bool> _isRunning = isRunning ?? (n =>
    {
        var p = Process.GetProcessesByName(n);
        foreach (var x in p) x.Dispose();
        return p.Length > 0;
    });

    public IReadOnlyList<CleanTarget> Targets() => CleanCatalog.Build(folders);
    public bool IsBlocked(CleanTarget t) => t.Process is not null && _isRunning(t.Process);

    public CleanSize Measure(CleanTarget t, CancellationToken ct = default)
    {
        if (t.IsRecycleBin) return bin.Query();
        long bytes = 0; int files = 0;
        try
        {
            foreach (var root in ValidRoots(t))
                foreach (var f in Files(root, t.MinAgeHours, ct)) { bytes += f.Length; files++; }
        }
        catch (UnauthorizedAccessException) { return new(0, 0, false); }
        return new(bytes, files);
    }

    public CleanResult Clean(CleanTarget t, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        if (IsBlocked(t)) return new(0, 0, 0, "Feche o navegador e tente de novo.");
        if (t.IsRecycleBin)
        {
            var q = bin.Query();
            if (!simulate && q.Files > 0) bin.Empty();
            return new(q.Bytes, q.Files, 0);
        }
        long bytes = 0; int files = 0, skipped = 0;
        foreach (var root in ValidRoots(t))
        {
            foreach (var f in Files(root, t.MinAgeHours, ct))
            {
                if (ct.IsCancellationRequested) return new(bytes, files, skipped, "Cancelado.");
                long len = f.Length;
                if (simulate || SafeDelete.Try(f.FullName, false)) { bytes += len; files++; } else skipped++;
                if ((files + skipped) % 200 == 0) progress?.Report(new(null, $"{t.Name}: {files} arquivos, {Text.Size(bytes)}"));
            }
            if (!simulate && root.Recursive) RemoveEmptyDirs(root.Path, t.MinAgeHours, ct);
        }
        return new(bytes, files, skipped);
    }

    IEnumerable<CleanRoot> ValidRoots(CleanTarget t) =>
        t.Roots.Where(r => CleanCatalog.IsAllowedRoot(folders, r.Path) && Directory.Exists(r.Path) && SafeDelete.IsRealPath(r.Path));

    static IEnumerable<FileInfo> Files(CleanRoot root, int minAge, CancellationToken ct)
    {
        var limit = DateTime.Now.AddHours(-minAge);
        var stack = new Stack<(DirectoryInfo Dir, bool Top)>();
        stack.Push((new(root.Path), true));
        while (stack.TryPop(out var d))
        {
            if (ct.IsCancellationRequested) yield break;
            FileSystemInfo[] items;
            try { items = d.Dir.GetFileSystemInfos(); }
            catch (Exception e) when (!d.Top && e is IOException or UnauthorizedAccessException) { if (d.Top) throw; continue; }
            foreach (var i in items)
            {
                if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue; // links simbólicos e junctions nunca são seguidos
                if (i is DirectoryInfo sub)
                {
                    // ".net" guarda componentes de aplicativos .NET em uso, inclusive deste.
                    if (root.Recursive && !(d.Top && sub.Name == ".net")) stack.Push((sub, false));
                }
                else if (i is FileInfo f && (minAge == 0 || (f.LastWriteTime < limit && f.CreationTime < limit)) && (root.Pattern == "*" || System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(root.Pattern, f.Name)))
                    yield return f;
            }
        }
    }

    static bool RemoveEmptyDirs(string path, int minAge, CancellationToken ct, bool top = true)
    {
        if (ct.IsCancellationRequested) return false;
        bool empty = true;
        try
        {
            foreach (var i in new DirectoryInfo(path).EnumerateFileSystemInfos())
                if (i is DirectoryInfo d && (d.Attributes & FileAttributes.ReparsePoint) == 0 && !(top && d.Name == ".net"))
                    empty &= RemoveEmptyDirs(d.FullName, minAge, ct, false);
                else empty = false;
            if (top || !empty) return false;
            if (minAge > 0 && Directory.GetCreationTime(path) > DateTime.Now.AddHours(-minAge)) return false;
            return SafeDelete.Try(path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Lado administrador: só aceita itens do catálogo que realmente exigem elevação.</summary>
    public Task<AdminResult> HandleAdmin(AdminRequest r, IProgress<OpProgress>? p, CancellationToken ct) => Task.Run(() =>
    {
        var chosen = Targets().Where(t => t.NeedsAdmin && r.Ids?.Contains(t.Id) == true).ToList();
        if (chosen.Count == 0) return new AdminResult(false, "Nenhum item permitido.");
        if (r.Kind == AdminKind.Measure)
        {
            var s = chosen.Select(t => Measure(t, ct)).ToList();
            return new(s.All(x => x.Accessible), "Medido", s.Sum(x => x.Bytes), s.Sum(x => x.Files));
        }
        var res = chosen.Select(t => Clean(t, p, ct)).ToList();
        return new(true, ct.IsCancellationRequested ? "Cancelado." : "Concluído", res.Sum(x => x.Bytes), res.Sum(x => x.Files), res.Sum(x => x.Skipped));
    });
}

/// <summary>
/// Apaga pelo identificador aberto do arquivo, depois de conferir que ele está mesmo onde deveria.
/// Assim, trocar uma pasta por um link no meio da limpeza não leva a exclusão para outro lugar.
/// Arquivos em uso não abrem com acesso exclusivo e por isso são ignorados.
/// </summary>
public static unsafe class SafeDelete
{
    public static bool Try(string fullPath, bool directory)
    {
        var path = @"\\?\" + fullPath;
        using var h = CreateFileW(path, 0x10080, 0, 0, 3, 0x02200000, 0); // DELETE|READ_ATTRIBUTES, exclusivo, sem seguir links
        if (h.IsInvalid) return false;
        BASIC_INFO info;
        if (!GetFileInformationByHandleEx(h, 0, &info, (uint)sizeof(BASIC_INFO))) return false;
        if ((info.Attributes & 0x400) != 0 || ((info.Attributes & 0x10) != 0) != directory) return false;
        if (!string.Equals(FinalPath(h), path, StringComparison.OrdinalIgnoreCase)) return false;
        byte delete = 1;
        return SetFileInformationByHandle(h, 4, &delete, 1);
    }

    /// <summary>Falso se qualquer parte do caminho passar por link simbólico ou junction.</summary>
    public static bool IsRealPath(string dir)
    {
        var path = @"\\?\" + Path.GetFullPath(dir);
        using var h = CreateFileW(path, 0x80, 7, 0, 3, 0x02000000, 0);
        return !h.IsInvalid && string.Equals(FinalPath(h), path, StringComparison.OrdinalIgnoreCase);
    }

    static string FinalPath(SafeFileHandle h)
    {
        var buf = new char[32768];
        fixed (char* p = buf) { var n = GetFinalPathNameByHandleW(h, p, (uint)buf.Length, 0); return n == 0 || n >= buf.Length ? "" : new string(p, 0, (int)n); }
    }

    [StructLayout(LayoutKind.Sequential)] struct BASIC_INFO { public long a, b, c, d; public uint Attributes; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint access, uint share, nint sec, uint mode, uint flags, nint t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int cls, void* info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetFileInformationByHandle(SafeFileHandle h, int cls, void* info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, char* buf, uint size, uint flags);
}

public sealed class WindowsRecycleBin : IRecycleBin
{
    public CleanSize Query()
    {
        var i = new SHQUERYRBINFO { cb = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBinW(null, ref i) == 0 ? new(i.Size, (int)i.Count) : new(0, 0);
    }
    public void Empty()
    {
        var hr = SHEmptyRecycleBinW(0, null, 7); // a confirmação já foi feita pelo aplicativo
        if (hr != 0) throw new COMException("O Windows não conseguiu esvaziar a Lixeira.", hr);
    }
    [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO { public int cb; public long Size, Count; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string? root, ref SHQUERYRBINFO i);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(nint hwnd, string? root, uint flags);
}
