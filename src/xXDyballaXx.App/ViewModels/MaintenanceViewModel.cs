using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed partial class MaintenanceItem(MaintenanceTask task, string? drive = null, bool available = true) : ObservableObject
{
    public MaintenanceTask Task { get; } = task;
    public string? Drive { get; } = drive;
    public bool Available { get; } = available;
    [ObservableProperty] string result = "";
}

public sealed partial class MaintenanceViewModel(AppServices s) : PageViewModel(s)
{
    [ObservableProperty] IReadOnlyList<MaintenanceItem> items = [];

    protected override async Task OnLoadAsync()
    {
        if (Items.Count > 0) return; // mantém o último resultado visível
        var drives = await Task.Run(StorageInfo.Drives);
        Items =
        [
            .. MaintenanceService.Tasks.Select(t => new MaintenanceItem(t)),
            .. drives.Select(d => new MaintenanceItem(new(MaintenanceService.Optimize,
                d.IsSsd switch { true => $"Otimizar {d.Letter} (SSD, TRIM)", false => $"Desfragmentar {d.Letter} (HD)", _ => $"Otimizar {d.Letter}" },
                d.IsSsd switch
                {
                    true => "Avisa o SSD quais blocos estão livres. Não desfragmenta, porque isso só gastaria o SSD.",
                    false => "Junta pedaços de arquivos espalhados pelo HD. Pode demorar horas.",
                    _ => "O tipo deste disco não foi identificado. Por segurança, ele não pode ser otimizado aqui."
                },
                d.IsSsd == true ? "Ganho esperado: mantém a velocidade de gravação. O Windows já faz isso sozinho toda semana." : "Ganho esperado: carregamentos mais rápidos em HD fragmentado.", Risk.Low, true), d.Letter, d.IsSsd is not null))
        ];
    }

    [RelayCommand]
    async Task Run(MaintenanceItem item)
    {
        await ConfirmAndRunAsync(new(item.Task.Title + "?", [item.Task.What], "Executar") { NeedsAdmin = true }, item.Task.Title, item.Task.Cancellable, async (p, ct) =>
        {
            var r = await S.Admin.RunAsync(new(AdminKind.Maintenance, Ids: [item.Task.Id], Drive: item.Drive), p, ct);
            S.History.AddInfo("Manutenção", item.Task.Title, (r.Ok ? "" : "Não concluído. ") + r.Message);
            item.Result = r.Message;
            return r.Message;
        });
    }
}
