using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed partial class Meter(string name) : ObservableObject
{
    readonly Queue<double> _values = new(Enumerable.Repeat(0.0, 60));
    public string Name { get; } = name;
    [ObservableProperty] double percent;
    [ObservableProperty] string valueText = "—";
    [ObservableProperty] string detail = "";
    [ObservableProperty] PointCollection line = [];
    public void Push(double? v, string? text = null)
    {
        Percent = v ?? 0;
        ValueText = v is null ? "não disponível" : $"{v:0}%";
        Detail = text ?? "";
        _values.Dequeue(); _values.Enqueue(Percent);
        Line = new(_values.Select((y, x) => new Point(x * 4, 40 - y * 0.38)));
    }
}

public sealed record InfoRow(string Name, string Value, string Detail);

public sealed partial class HomeViewModel : PageViewModel
{
    readonly LiveUsage _live = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Action<string> _navigate;
    bool _sampling;
    public Meter Cpu { get; } = new("Processador");
    public Meter Memory { get; } = new("Memória");
    public Meter Disk { get; } = new("Disco mais ocupado");
    [ObservableProperty] IReadOnlyList<InfoRow> hardware = [];
    [ObservableProperty] IReadOnlyList<Recommendation> recommendations = [];
    [ObservableProperty] IReadOnlyList<MeasurementRow> measurements = [];
    HardwareInfo? _hw;

    public HomeViewModel(AppServices s, Action<string> navigate) : base(s)
    {
        _navigate = navigate;
        _timer.Tick += async (_, _) => await SampleAsync();
        s.Measure.Changed += () => Application.Current?.Dispatcher.BeginInvoke(ShowMeasurements);
        ShowMeasurements();
    }

    public override void OnShown() => _timer.Start();
    public override void OnHidden() => _timer.Stop();

    async Task SampleAsync()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var u = await Task.Run(_live.Sample);
            Cpu.Push(u.Cpu);
            Memory.Push(100.0 * u.MemoryUsed / u.MemoryTotal, $"{Text.Size(u.MemoryUsed)} de {Text.Size(u.MemoryTotal)}");
            Disk.Push(u.Disk);
        }
        finally { _sampling = false; }
    }

    protected override async Task OnLoadAsync()
    {
        await SampleAsync();
        _hw ??= await Task.Run(() => HardwareReader.ReadAsync(S.Registry));
        var drives = await Task.Run(StorageInfo.Drives);
        var hw = _hw with { Drives = drives };
        var displays = await Task.Run(S.System.Displays);
        Hardware =
        [
            new("Processador", hw.Cpu, $"{hw.Cores} núcleos, {hw.Threads} threads"),
            new("Placa de vídeo", hw.Gpu, "Driver " + hw.GpuDriver),
            new("Memória", $"{hw.RamGb:0} GB", hw.RamDetail),
            new("Windows", hw.Windows, ""),
            .. drives.Select(d => new InfoRow($"Disco {d.Letter}", $"{Text.Size(d.Free)} livres de {Text.Size(d.Total)}", d.TypeText)),
            .. displays.Select(d => new InfoRow(d.Name, $"{d.Width} x {d.Height} a {d.CurrentHz} Hz", d.BelowMaximum ? $"Aceita até {d.MaxHz} Hz" : "Na taxa máxima desta resolução")),
        ];
        Recommendations = await Task.Run(() => RecommendationEngine.For(hw, displays, S.Startup.CountEnabled(), S.Cleanup.Targets().Where(t => t.Recommended).Sum(t => S.Cleanup.Measure(t).Bytes)));
        ShowMeasurements();
    }

    void ShowMeasurements() => Measurements = MeasurementService.Compare(S.Measure.Data);
    [RelayCommand] void Open(string page) => _navigate(page);
    [RelayCommand] async Task MeasureBefore() => S.Measure.SetBefore(await Task.Run(MeasurementService.Take));
    [RelayCommand] async Task MeasureAfter() => S.Measure.SetAfter(await Task.Run(MeasurementService.Take));
}
