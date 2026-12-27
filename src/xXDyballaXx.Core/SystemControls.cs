using System.Runtime.InteropServices;
using System.Text;

namespace xXDyballaXx.Core;

public sealed record PowerPlan(string Id, string Name);
public sealed record DisplayInfo(string Name, int Width, int Height, int CurrentHz, int MaxHz)
{
    public bool BelowMaximum => CurrentHz + 1 < MaxHz; // 59/60 Hz são equivalentes
}
/// <summary>Supported nulo = o driver não informou.</summary>
public sealed record HagsInfo(bool? Supported, bool Enabled);

public interface ISystemControls
{
    IReadOnlyList<PowerPlan> PowerPlans();
    string ActivePlan();
    void SetActivePlan(string id);
    bool AnimationsEnabled();
    void SetAnimations(bool on);
    IReadOnlyList<DisplayInfo> Displays();
    HagsInfo Hags();
    void NotifySettingsChanged();
}

public sealed class SimulatedSystemControls : ISystemControls
{
    readonly ISystemControls? _base;
    string? _plan;
    bool? _anim;
    public SimulatedSystemControls(ISystemControls? readOnlyBase = null) => _base = readOnlyBase;

    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public const string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

    public IReadOnlyList<PowerPlan> PowerPlans() => _base?.PowerPlans() ?? [new(Balanced, "Equilibrado"), new(High, "Alto desempenho")];
    public string ActivePlan() => _plan ?? _base?.ActivePlan() ?? Balanced;
    public void SetActivePlan(string id) => _plan = id;
    public bool AnimationsEnabled() => _anim ?? _base?.AnimationsEnabled() ?? true;
    public void SetAnimations(bool on) => _anim = on;
    public IReadOnlyList<DisplayInfo> Displays() => _base?.Displays() ?? [new("Monitor simulado", 1920, 1080, 60, 144)];
    public HagsInfo Hags() => _base?.Hags() ?? new(true, false);
    public void NotifySettingsChanged() { }
}

public sealed unsafe partial class WindowsSystemControls : ISystemControls
{
    public IReadOnlyList<PowerPlan> PowerPlans()
    {
        var list = new List<PowerPlan>();
        for (uint i = 0; ; i++)
        {
            Guid g; uint size = 16;
            if (PowerEnumerate(0, null, null, 16, i, &g, ref size) != 0) break;
            list.Add(new(g.ToString(), PlanName(g)));
        }
        return list;
    }

    static string PlanName(Guid g)
    {
        uint size = 0;
        PowerReadFriendlyName(0, &g, null, null, null, ref size);
        if (size == 0) return g.ToString();
        var buf = new byte[size];
        fixed (byte* p = buf)
            if (PowerReadFriendlyName(0, &g, null, null, p, ref size) != 0) return g.ToString();
        return Encoding.Unicode.GetString(buf).TrimEnd('\0');
    }

    public string ActivePlan()
    {
        if (PowerGetActiveScheme(0, out var p) != 0) return "";
        try { return Marshal.PtrToStructure<Guid>(p).ToString(); } finally { Marshal.FreeHGlobal(p); }
    }

    public void SetActivePlan(string id)
    {
        var g = Guid.Parse(id);
        var r = PowerSetActiveScheme(0, &g);
        if (r != 0) throw new System.ComponentModel.Win32Exception((int)r, "O Windows recusou a troca do plano de energia.");
    }

    public bool AnimationsEnabled()
    {
        int v = 1;
        SystemParametersInfoW(0x1042, 0, (nint)(&v), 0); // SPI_GETCLIENTAREAANIMATION
        return v != 0;
    }

    public void SetAnimations(bool on)
    {
        if (!SystemParametersInfoW(0x1043, 0, on ? 1 : 0, 3)) // SPI_SETCLIENTAREAANIMATION, salvar e avisar
            throw new System.ComponentModel.Win32Exception();
    }

    public void NotifySettingsChanged()
    {
        fixed (char* s = "ImmersiveColorSet")
            SendNotifyMessageW(0xFFFF, 0x001A, 0, (nint)s);
    }

    public IReadOnlyList<DisplayInfo> Displays()
    {
        var list = new List<DisplayInfo>();
        var dev = new DISPLAY_DEVICE { cb = sizeof(DISPLAY_DEVICE) };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref dev, 0); i++, dev.cb = sizeof(DISPLAY_DEVICE))
        {
            if ((dev.StateFlags & 1) == 0) continue; // não faz parte da área de trabalho
            var name = new string(dev.DeviceName);
            var m = new DEVMODE { dmSize = (ushort)sizeof(DEVMODE) };
            if (!EnumDisplaySettingsW(name, -1, ref m)) continue;
            int w = m.dmPelsWidth, h = m.dmPelsHeight, hz = m.dmDisplayFrequency, max = hz;
            for (int j = 0; EnumDisplaySettingsW(name, j, ref m); j++)
                if (m.dmPelsWidth == w && m.dmPelsHeight == h) max = Math.Max(max, m.dmDisplayFrequency);
            list.Add(new($"Monitor {list.Count + 1}", w, h, hz, max));
        }
        return list;
    }

    /// <summary>Pergunta ao driver de vídeo se há agendamento por hardware (KMTQAITYPE_WDDM_2_7_CAPS).</summary>
    public HagsInfo Hags()
    {
        bool any = false, sup = false, en = false;
        var dev = new DISPLAY_DEVICE { cb = sizeof(DISPLAY_DEVICE) };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref dev, 0); i++, dev.cb = sizeof(DISPLAY_DEVICE))
        {
            if ((dev.StateFlags & 1) == 0) continue;
            var open = new OPENADAPTER();
            new ReadOnlySpan<char>(dev.DeviceName, 32).CopyTo(new Span<char>(open.DeviceName, 32));
            if (D3DKMTOpenAdapterFromGdiDisplayName(ref open) != 0) continue;
            uint caps = 0;
            var q = new QUERYADAPTER { hAdapter = open.hAdapter, Type = 70, pData = &caps, Size = 4 };
            if (D3DKMTQueryAdapterInfo(ref q) == 0) { any = true; sup |= (caps & 1) != 0; en |= (caps & 2) != 0; }
            uint h = open.hAdapter;
            D3DKMTCloseAdapter(&h);
        }
        return new(any ? sup : null, en);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE { public int cb; public fixed char DeviceName[32]; public fixed char DeviceString[128]; public int StateFlags; public fixed char DeviceID[128]; public fixed char DeviceKey[128]; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        public fixed char dmDeviceName[32]; public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput; public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        public fixed char dmFormName[32]; public ushort dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int r1, r2, r3, r4, r5, r6, r7, r8;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OPENADAPTER { public fixed char DeviceName[32]; public uint hAdapter; public long Luid; public uint VidPn; }
    [StructLayout(LayoutKind.Sequential)]
    struct QUERYADAPTER { public uint hAdapter; public int Type; public void* pData; public uint Size; }

    [DllImport("powrprof.dll")] static extern uint PowerEnumerate(nint root, Guid* scheme, Guid* sub, uint access, uint index, Guid* buffer, ref uint size);
    [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(nint root, Guid* scheme, Guid* sub, Guid* setting, byte* buffer, ref uint size);
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(nint root, Guid* scheme);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfoW(uint action, uint p, nint v, uint ini);
    [DllImport("user32.dll")] static extern bool SendNotifyMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string? dev, uint i, ref DISPLAY_DEVICE d, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, ref DEVMODE m);
    [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromGdiDisplayName(ref OPENADAPTER a);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref QUERYADAPTER a);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(uint* h);
}
