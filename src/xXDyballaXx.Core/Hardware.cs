using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace xXDyballaXx.Core;

/// <summary>IsSsd nulo = tipo não identificado (nesse caso não otimizamos o disco).</summary>
public sealed record DriveSummary(string Letter, long Total, long Free, bool? IsSsd)
{
    public string TypeText => IsSsd switch { true => "SSD", false => "HD", _ => "tipo não identificado" };
}

public sealed record HardwareInfo(string Cpu, int Cores, int Threads, double RamGb, string RamDetail, string Gpu, string GpuDriver,
    string Windows, IReadOnlyList<DriveSummary> Drives, bool? VbsOn, bool? MemoryIntegrityOn);

public static class HardwareReader
{
    static List<T> Query<T>(string scope, string wql, Func<ManagementObject, T> map)
    {
        try
        {
            using var s = new ManagementObjectSearcher(scope, wql);
            using var r = s.Get();
            return [.. r.Cast<ManagementObject>().Select(o => { using (o) return map(o); })];
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { return []; }
    }

    public static async Task<HardwareInfo> ReadAsync(IRegistryStore registry)
    {
        const string cim = @"root\cimv2";
        var cpu = Task.Run(() => Query(cim, "SELECT Name,NumberOfCores,NumberOfLogicalProcessors FROM Win32_Processor",
            o => (Name: $"{o["Name"]}".Trim(), Cores: Convert.ToInt32(o["NumberOfCores"]), Threads: Convert.ToInt32(o["NumberOfLogicalProcessors"]))));
        var ram = Task.Run(() => Query(cim, "SELECT Capacity,ConfiguredClockSpeed FROM Win32_PhysicalMemory",
            o => (Gb: Convert.ToInt64(o["Capacity"]) / 1073741824.0, Mhz: Convert.ToInt32(o["ConfiguredClockSpeed"] ?? 0))));
        var gpu = Task.Run(() => Query(cim, "SELECT Name,DriverVersion,AdapterRAM FROM Win32_VideoController",
            o => (Name: $"{o["Name"]}", Driver: $"{o["DriverVersion"]}")));
        var vbs = Task.Run(ReadVbs);
        await Task.WhenAll(cpu, ram, gpu, vbs);

        var c = cpu.Result.FirstOrDefault();
        var g = gpu.Result.FirstOrDefault(x => !x.Name.Contains("Basic", StringComparison.OrdinalIgnoreCase) && !x.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase));
        var ntPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string Nt(string n) => registry.Get(RegHive.LocalMachine, ntPath, n)?.Data ?? "";
        var edition = Nt("EditionID") switch { "Professional" => "Pro", "Core" or "CoreSingleLanguage" => "Home", var x => x };
        var windows = $"Windows {(Environment.OSVersion.Version.Build >= 22000 ? "11" : "10")} {edition} {Nt("DisplayVersion")} (compilação {Nt("CurrentBuildNumber")}.{Nt("UBR")})";
        var mods = ram.Result;
        return new(c.Name ?? "Não identificado", c.Cores, c.Threads, mods.Count > 0 ? mods.Sum(m => m.Gb) : LiveUsage.TotalMemory() / 1073741824.0,
            mods.Count > 0 ? $"{mods.Count} módulo(s) a {mods.Min(m => m.Mhz)} MHz" : "Detalhes não disponíveis",
            g.Name ?? "Não identificada", g.Driver ?? "", windows, StorageInfo.Drives(),
            vbs.Result.On, vbs.Result.Hvci);
    }

    /// <summary>Segurança baseada em virtualização e Integridade de Memória; nulo se o Windows não informar.</summary>
    public static (bool? On, bool? Hvci) ReadVbs() => Query<(bool?, bool?)>(@"root\Microsoft\Windows\DeviceGuard", "SELECT VirtualizationBasedSecurityStatus,SecurityServicesRunning FROM Win32_DeviceGuard",
        o => (Convert.ToInt32(o["VirtualizationBasedSecurityStatus"]) == 2, (o["SecurityServicesRunning"] as Array)?.Cast<object>().Any(x => Convert.ToInt32(x) == 2) ?? false)).FirstOrDefault();
}

public static unsafe class StorageInfo
{
    public static IReadOnlyList<DriveSummary> Drives() =>
        [.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new DriveSummary(d.Name[..2], d.TotalSize, d.TotalFreeSpace, IsSsd(d.Name[0])))];

    /// <summary>Pergunta ao disco se há "penalidade de busca": HD tem, SSD não tem. Não exige administrador.</summary>
    public static bool? IsSsd(char letter)
    {
        using var h = Open($@"\\.\{letter}:");
        if (h.IsInvalid) return null;
        int* query = stackalloc int[3]; query[0] = 7; query[1] = 0; query[2] = 0; // StorageDeviceSeekPenaltyProperty
        byte* res = stackalloc byte[12];
        return DeviceIoControl(h, 0x2D1400, query, 12, res, 12, out var n, 0) && n >= 9 ? res[8] == 0 : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DISK_PERFORMANCE
    {
        public long BytesRead, BytesWritten, ReadTime, WriteTime, IdleTime; public uint ReadCount, WriteCount, QueueDepth, SplitCount;
        public long QueryTime; public uint DeviceNumber; public fixed char Name[8];
    }

    public static List<(long Idle, long Time)?> DiskCounters()
    {
        var list = new List<(long, long)?>();
        for (int i = 0; i < 8; i++)
        {
            using var h = Open($@"\\.\PhysicalDrive{i}");
            DISK_PERFORMANCE p;
            list.Add(!h.IsInvalid && DeviceIoControl(h, 0x70020, null, 0, &p, (uint)sizeof(DISK_PERFORMANCE), out _, 0) ? (p.IdleTime, p.QueryTime) : null);
        }
        return list;
    }

    static SafeFileHandle Open(string path) => CreateFileW(path, 0, 3, 0, 3, 0, 0);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint sec, uint mode, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint code, void* inBuf, uint inSize, void* outBuf, uint outSize, out uint returned, nint ov);
}

public sealed record UsageSample(double Cpu, long MemoryUsed, long MemoryTotal, double? Disk);

public sealed class LiveUsage
{
    long _idle, _total;
    List<(long Idle, long Time)?> _disks = [];

    public UsageSample Sample()
    {
        GetSystemTimes(out var idle, out var kernel, out var user); // o tempo de kernel já inclui o ocioso
        var total = kernel + user;
        var cpu = _total == 0 || total == _total ? 0 : 100.0 * (1 - (double)(idle - _idle) / (total - _total));
        (_idle, _total) = (idle, total);

        var now = StorageInfo.DiskCounters();
        double? disk = null;
        for (int i = 0; i < Math.Min(now.Count, _disks.Count); i++)
            if (now[i] is { } b && _disks[i] is { } a && b.Time > a.Time)
                disk = Math.Max(disk ?? 0, Math.Clamp(100.0 * (1 - (double)(b.Idle - a.Idle) / (b.Time - a.Time)), 0, 100));
        _disks = now;
        var m = Memory();
        return new(Math.Clamp(cpu, 0, 100), (long)(m.TotalPhys - m.AvailPhys), (long)m.TotalPhys, disk);
    }

    public static long TotalMemory() => (long)Memory().TotalPhys;
    public static long UsedMemory() { var m = Memory(); return (long)(m.TotalPhys - m.AvailPhys); }
    static MEMORYSTATUSEX Memory()
    {
        var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        return m;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExt; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}

public sealed record Snapshot(DateTime When, long? BootMs, long MemoryUsed, int Processes, long FreeSpace);
public sealed class MeasurementPair { public Snapshot? Before { get; set; } public Snapshot? After { get; set; } }

/// <summary>Só guarda números lidos do Windows; o que não puder ser lido fica como "não disponível".</summary>
public sealed class MeasurementService(string? path)
{
    readonly JsonFile<MeasurementPair> _file = new(path);
    MeasurementPair? _data;
    public MeasurementPair Data => _data ??= _file.Load();
    public event Action? Changed;

    public static Snapshot Take()
    {
        var procs = Process.GetProcesses();
        foreach (var p in procs) p.Dispose();
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        return new(DateTime.Now, BootDuration(), LiveUsage.UsedMemory(), procs.Length, drive.TotalFreeSpace);
    }

    /// <summary>Duração da última inicialização registrada pelo próprio Windows (evento 100), se existir.</summary>
    static long? BootDuration()
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("Microsoft-Windows-Diagnostics-Performance/Operational", PathType.LogName, "*[System[(EventID=100)]]") { ReverseDirection = true });
            using var e = reader.ReadEvent();
            if (e is null) return null;
            // Um evento de outra inicialização não representa a atual.
            var bootedAt = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
            if (e.TimeCreated is not { } t || t < bootedAt.AddMinutes(-5)) return null;
            var data = System.Xml.Linq.XElement.Parse(e.ToXml()).Descendants().FirstOrDefault(x => (string?)x.Attribute("Name") == "BootTime");
            return long.TryParse(data?.Value, out var ms) ? ms : null;
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or System.Xml.XmlException) { return null; }
    }

    public void SetBefore(Snapshot s) { Data.Before = s; Data.After = null; Save(); }
    public void SetAfter(Snapshot s) { Data.After = s; Save(); }
    void Save() { _file.Save(Data); Changed?.Invoke(); }

    public static IReadOnlyList<MeasurementRow> Compare(MeasurementPair d)
    {
        static string Boot(Snapshot? s) => s is null ? "—" : s.BootMs is { } ms ? $"{ms / 1000.0:0.0} s" : "não disponível";
        var (a, b) = (d.Before, d.After);
        return
        [
            new("Tempo de inicialização", Boot(a), Boot(b), a?.BootMs is { } x && b?.BootMs is { } y ? $"{(y - x) / 1000.0:+0.0;-0.0;0} s" : "—"),
            new("Memória em uso", a is null ? "—" : Text.Size(a.MemoryUsed), b is null ? "—" : Text.Size(b.MemoryUsed), a is null || b is null ? "—" : Text.SignedSize(b.MemoryUsed - a.MemoryUsed)),
            new("Processos ativos", a?.Processes.ToString() ?? "—", b?.Processes.ToString() ?? "—", a is null || b is null ? "—" : $"{b.Processes - a.Processes:+0;-0;0}"),
            new("Espaço livre no disco do Windows", a is null ? "—" : Text.Size(a.FreeSpace), b is null ? "—" : Text.Size(b.FreeSpace), a is null || b is null ? "—" : Text.SignedSize(b.FreeSpace - a.FreeSpace)),
        ];
    }
}
public sealed record MeasurementRow(string Name, string Before, string After, string Difference);

public static class Text
{
    static readonly System.Globalization.CultureInfo Br = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
    public static string Size(long b) => b switch
    {
        >= 1L << 30 => (b / 1073741824.0).ToString("0.0", Br) + " GB",
        >= 1L << 20 => (b / 1048576.0).ToString("0", Br) + " MB",
        >= 1L << 10 => (b / 1024.0).ToString("0", Br) + " KB",
        _ => b + " B"
    };
    public static string SignedSize(long b) => (b > 0 ? "+" : b < 0 ? "-" : "") + Size(Math.Abs(b));
}

public sealed record Recommendation(string Title, string Description, string Page);

public static class RecommendationEngine
{
    public static IReadOnlyList<Recommendation> For(HardwareInfo hw, IReadOnlyList<DisplayInfo> displays, int startupEnabled, long reclaimable)
    {
        var list = new List<Recommendation>();
        foreach (var d in displays.Where(d => d.BelowMaximum))
            list.Add(new($"{d.Name} abaixo da taxa máxima", $"Está em {d.CurrentHz} Hz, mas aceita {d.MaxHz} Hz nesta resolução.", "desempenho"));
        foreach (var d in hw.Drives.Where(d => d.Total > 0 && (double)d.Free / d.Total < 0.10))
            list.Add(new($"Pouco espaço em {d.Letter}", $"Restam {Text.Size(d.Free)}. Menos de 10% livre pode deixar o Windows e os jogos lentos.", "limpeza"));
        if (reclaimable > 1L << 30)
            list.Add(new("Arquivos temporários acumulados", $"Há cerca de {Text.Size(reclaimable)} que podem ser limpos. Isso libera espaço, mas não aumenta o FPS.", "limpeza"));
        if (startupEnabled > 3)
            list.Add(new("Programas abrindo com o Windows", $"{startupEnabled} programas estão ativados. Desative os que você não usa sempre.", "inicializacao"));
        if (hw.RamGb <= 16.5)
            list.Add(new("Feche programas pesados ao jogar", $"Com {hw.RamGb:0} GB de memória, navegador e papel de parede animado disputam espaço com o jogo. O Modo Jogo fecha só os que você escolher.", "jogo"));
        if (hw.MemoryIntegrityOn == true)
            list.Add(new("Integridade de Memória ligada", "Pode reduzir um pouco o desempenho em alguns jogos, mas protege contra programas maliciosos. O aplicativo apenas informa e não altera isso.", "desempenho"));
        return list;
    }
}
