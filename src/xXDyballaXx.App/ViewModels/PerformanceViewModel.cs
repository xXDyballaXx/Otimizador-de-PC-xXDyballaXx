using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed record MonitorRow(string Text, bool Warning);

public sealed partial class PerformanceHeader(Action changed) : ObservableObject
{
    [ObservableProperty] IReadOnlyList<PowerPlan> plans = [];
    [ObservableProperty] PowerPlan? selectedPlan;
    [ObservableProperty] string activePlanName = "";
    [ObservableProperty] IReadOnlyList<MonitorRow> monitors = [];
    [ObservableProperty] string memoryIntegrity = "";
    public string ActiveId { get; set; } = "";
    partial void OnSelectedPlanChanged(PowerPlan? value) => changed();
    [RelayCommand] void OpenDisplaySettings() => Process.Start(new ProcessStartInfo("ms-settings:display-advanced") { UseShellExecute = true });
}

public sealed class PerformanceViewModel : OptionsViewModel
{
    readonly PerformanceHeader _header;
    public override object? Header => _header;

    public PerformanceViewModel(AppServices s) : base(s, "Desempenho", "Veja o estado atual de cada ajuste e mude só o que fizer sentido para você. O que não tem ganho comprovado não é recomendado.", true,
        () => TweakCatalog.Performance(s.Registry, s.System)) => _header = new(Update);

    protected override async Task OnLoadAsync()
    {
        var (plans, active, displays, hvci) = await Task.Run(() => (S.System.PowerPlans(), S.System.ActivePlan(), S.System.Displays(), HardwareReader.ReadVbs().Hvci));
        // Planos com o mesmo nome recebem um pedaço do código para dar para diferenciar.
        _header.ActiveId = active;
        _header.Plans = [.. plans.Select(p => plans.Count(x => x.Name == p.Name) > 1 ? p with { Name = $"{p.Name} ({p.Id[..4]})" } : p)];
        _header.SelectedPlan = _header.Plans.FirstOrDefault(p => p.Id == active);
        _header.ActivePlanName = _header.SelectedPlan?.Name ?? "não identificado";
        _header.Monitors = [.. displays.Select(d => new MonitorRow(d.BelowMaximum
            ? $"{d.Name}: {d.CurrentHz} Hz. Atenção: aceita até {d.MaxHz} Hz nesta resolução ({d.Width} x {d.Height})."
            : $"{d.Name}: {d.CurrentHz} Hz, a taxa máxima desta resolução ({d.Width} x {d.Height}).", d.BelowMaximum))];
        _header.MemoryIntegrity = hvci switch
        {
            true => "Está ligada. Ela pode reduzir um pouco o desempenho em alguns jogos, e o efeito varia conforme o processador. Desligar deixaria o Windows mais exposto a programas maliciosos e drivers perigosos, e alguns jogos com antitrapaça podem exigi-la. Por segurança, este aplicativo apenas informa e não altera.",
            false => "Está desligada. Este aplicativo apenas informa e não altera.",
            _ => "O Windows não informou o estado."
        };
        await base.OnLoadAsync();
    }

    protected override IReadOnlyList<PlannedChange> ExtraChanges() => _header.SelectedPlan is { } p && p.Id != _header.ActiveId
        ? [new("Desempenho", $"Plano de energia: {_header.ActivePlanName} → {p.Name}", [SettingChange.Plan(_header.ActiveId, p.Id)])] : [];
}
