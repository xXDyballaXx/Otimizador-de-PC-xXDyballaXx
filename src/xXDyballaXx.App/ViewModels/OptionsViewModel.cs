using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using xXDyballaXx.Core;

namespace xXDyballaXx.App.ViewModels;

public sealed partial class OptionItem : ObservableObject
{
    public OptionDef Def { get; }
    public OptionState State { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Dirty))] bool desired;
    public bool Dirty => State.Available && Desired != State.IsOn;
    public string RecommendedText => Def.Recommended switch { true => "Recomendado: ligado", false => "Recomendado: desligado", _ => "" };
    public OptionItem(OptionDef def) { Def = def; State = def.Read(); desired = State.IsOn; }
}

/// <summary>Tela de opções liga/desliga: a pessoa escolhe, revisa a lista e só então aplica.</summary>
public partial class OptionsViewModel(AppServices s, string title, string subtitle, bool showRisk, Func<IReadOnlyList<OptionDef>> source) : PageViewModel(s)
{
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public bool ShowRisk { get; } = showRisk;
    public virtual object? Header => null;
    [ObservableProperty] IReadOnlyList<OptionItem> items = [];
    [ObservableProperty] string total = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApplyCommand))] bool hasChanges;

    protected override async Task OnLoadAsync()
    {
        var list = await Task.Run(() => source().Select(d => new OptionItem(d)).ToList());
        foreach (var i in list) i.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(OptionItem.Dirty)) Update(); };
        Items = list;
        Update();
    }

    protected void Update()
    {
        int n = Items.Count(i => i.Dirty) + ExtraChanges().Count;
        HasChanges = n > 0;
        Total = n == 0 ? "Nenhuma mudança escolhida" : $"{n} mudança(s) para revisar";
    }

    /// <summary>Mudanças vindas do cabeçalho da tela (ex.: plano de energia).</summary>
    protected virtual IReadOnlyList<PlannedChange> ExtraChanges() => [];

    [RelayCommand] void SelectRecommended() { foreach (var i in Items) if (i.State.Available && i.Def.Recommended is { } r) i.Desired = r; }

    [RelayCommand(CanExecute = nameof(HasChanges))]
    async Task Apply()
    {
        var chosen = Items.Where(i => i.Dirty).ToList();
        var extra = ExtraChanges();
        var plan = chosen.Select(i => i.Def.PlanFor(i.Desired)).Concat(extra).ToList();
        var lines = chosen.Select(i => $"{i.Def.Title}: {(i.State.IsOn ? "ligado" : "desligado")} → {(i.Desired ? "ligado" : "desligado")}" + (i.Def.After == "" ? "" : $"\n{i.Def.After}"))
            .Concat(extra.Select(e => e.Description)).ToList();
        await ConfirmAndRunAsync(new("Aplicar estas mudanças?", lines, "Aplicar")
        {
            Warning = chosen.Any(i => i.Def.Risk != Risk.Low) ? "Há mudança de risco médio ou alto na lista. Leia a explicação dela antes de confirmar." : null,
            NeedsAdmin = plan.Any(p => p.Changes.Any(c => c.RequiresAdmin)),
            OfferRestorePoint = true,
        }, "Aplicando mudanças", false, async (_, _) => Summary(await S.History.ExecuteAsync(plan)));
    }
}
