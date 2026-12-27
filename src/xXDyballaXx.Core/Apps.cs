using System.Diagnostics;
using System.Text.RegularExpressions;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace xXDyballaXx.Core;

public enum AppCategory { Suggested, Normal, Protected }

/// <param name="Key">Nome completo do pacote (Loja) ou caminho da entrada no registro (programa comum).</param>
public sealed record AppEntry(string Key, string Name, string Publisher, string Version, long? Size, bool IsStore, AppCategory Category, string Reason)
{
    public string? UninstallCommand { get; init; }
}

public interface IAppManager
{
    IReadOnlyList<AppEntry> List();
    Task<string> RemoveAsync(AppEntry app, IProgress<OpProgress>? progress, CancellationToken ct);
}

public static partial class AppRules
{
    // Pacotes que o Windows, a Loja, os drivers ou outros aplicativos precisam.
    static readonly string[] ProtectedStore =
    [
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.SecHealthUI", "Microsoft.DesktopAppInstaller", "Microsoft.LanguageExperiencePack",
        "Microsoft.ApplicationCompatibilityEnhancements", "Microsoft.Ink.Handwriting", "Microsoft.WidgetsPlatformRuntime", "Microsoft.MicrosoftEdge", "Microsoft.StartExperiencesApp",
        "MicrosoftWindows.", "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.UI.", "Microsoft.VCLibs", "Microsoft.NET.", "Microsoft.WindowsAppRuntime",
        "AdvancedMicroDevicesInc", "NVIDIACorp", "AppUp.Intel", "RealtekSemiconductor", "DolbyLaboratories", "Microsoft.GamingServices", "Microsoft.XboxIdentityProvider",
        "Microsoft.OneDriveSync", "Microsoft.WindowsTerminal", "Microsoft.WindowsNotepad",
    ];
    static readonly Dictionary<string, string> SuggestedStore = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Clipchamp.Clipchamp"] = "Editor de vídeo. Dispensável se você não edita vídeos nele.",
        ["Microsoft.BingNews"] = "Notícias da Microsoft.",
        ["Microsoft.BingWeather"] = "Previsão do tempo, também disponível no navegador.",
        ["Microsoft.BingSearch"] = "Resultados da internet na busca do Windows.",
        ["Microsoft.MicrosoftOfficeHub"] = "Central do Microsoft 365 e Copilot. Não é o Word nem o Excel.",
        ["Microsoft.MicrosoftSolitaireCollection"] = "Paciência, com anúncios.",
        ["Microsoft.WindowsFeedbackHub"] = "Envio de opiniões para a Microsoft.",
        ["Microsoft.GetHelp"] = "Ajuda da Microsoft.",
        ["Microsoft.PowerAutomateDesktop"] = "Automação de tarefas de escritório.",
        ["Microsoft.Todos"] = "Lista de tarefas.",
        ["Microsoft.Windows.DevHome"] = "Painel para programadores.",
        ["Microsoft.OutlookForWindows"] = "Novo Outlook. Mantenha se você lê e-mails nele.",
        ["MSTeams"] = "Teams. Mantenha se você faz reuniões por ele.",
        ["Microsoft.YourPhone"] = "Vincular ao Celular. Mantenha se você conecta o celular ao PC.",
        ["MicrosoftCorporationII.QuickAssist"] = "Assistência remota.",
    };
    static readonly string[] ProtectedDesktop =
    [
        "redistributable", "driver", "chipset", "webview2", "microsoft edge", "compatibility fix", "windows sdk", ".net runtime", "windows desktop runtime", "microsoft .net",
        "amd software", "radeon", "nvidia", "geforce", "intel(r)", "realtek", "windows defender", "update health tools", "directx",
    ];

    public static (AppCategory, string) Classify(string name, string packageOrPublisher, bool store, bool system)
    {
        if (system) return (AppCategory.Protected, "Componente do Windows.");
        if (store)
        {
            if (packageOrPublisher.EndsWith("Extension", StringComparison.OrdinalIgnoreCase) || packageOrPublisher.EndsWith("Extensions", StringComparison.OrdinalIgnoreCase))
                return (AppCategory.Protected, "Suporte a formatos de imagem e vídeo usado por outros aplicativos.");
            if (ProtectedStore.Any(p => packageOrPublisher.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                return (AppCategory.Protected, "Componente do Windows, da Loja, de driver ou de segurança.");
            return SuggestedStore.TryGetValue(packageOrPublisher, out var why) ? (AppCategory.Suggested, why) : (AppCategory.Normal, "Aplicativo da Loja.");
        }
        return ProtectedDesktop.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase))
            ? (AppCategory.Protected, "Driver ou componente que outros programas usam.") : (AppCategory.Normal, "Programa instalado.");
    }

    /// <summary>Separa executável e argumentos sem passar por um interpretador de comandos.</summary>
    public static (string File, string Args)? ParseUninstall(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
            return Guid().Match(command) is { Success: true } g ? (Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/X" + g.Value) : null;
        var m = Quoted().Match(command);
        if (!m.Success) m = Plain().Match(command);
        return m.Success && Path.IsPathFullyQualified(m.Groups[1].Value) ? (m.Groups[1].Value, m.Groups[2].Value.Trim()) : null;
    }
    [GeneratedRegex(@"\{[0-9A-Fa-f\-]{36}\}")] private static partial Regex Guid();
    [GeneratedRegex("^\"([^\"]+\\.exe)\"(.*)$", RegexOptions.IgnoreCase)] private static partial Regex Quoted();
    [GeneratedRegex(@"^(.+?\.exe)(?:\s+(.*))?$", RegexOptions.IgnoreCase)] private static partial Regex Plain();
}

public sealed class WindowsAppManager(IRegistryStore registry) : IAppManager
{
    static readonly (RegHive, string)[] Roots =
    [
        (RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        (RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        (RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
    ];

    public IReadOnlyList<AppEntry> List() => [.. Desktop().Concat(Store()).OrderBy(a => a.Category).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];

    public IEnumerable<AppEntry> Desktop()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, root) in Roots)
            foreach (var sub in registry.SubKeys(hive, root))
            {
                var path = root + "\\" + sub;
                string? V(string n) => registry.Get(hive, path, n)?.Data;
                var name = V("DisplayName");
                if (string.IsNullOrWhiteSpace(name) || V("SystemComponent") == "1" || V("ParentKeyName") is not null || !seen.Add(name + V("DisplayVersion"))) continue;
                var (cat, why) = AppRules.Classify(name, V("Publisher") ?? "", false, false);
                var cmd = V("UninstallString");
                if (cat != AppCategory.Protected && AppRules.ParseUninstall(cmd) is null) (cat, why) = (AppCategory.Protected, "Não informa um desinstalador que possa ser aberto com segurança.");
                yield return new(hive + "|" + path, name, V("Publisher") ?? "", V("DisplayVersion") ?? "", long.TryParse(V("EstimatedSize"), out var kb) && kb > 0 ? kb * 1024 : null, false, cat, why) { UninstallCommand = cmd };
            }
    }

    static List<AppEntry> Store()
    {
        var list = new List<AppEntry>();
        foreach (var p in new PackageManager().FindPackagesForUser(""))
            try
            {
                if (p.IsFramework || p.IsResourcePackage) continue;
                var (cat, why) = AppRules.Classify(p.DisplayName, p.Id.Name, true, p.SignatureKind == PackageSignatureKind.System);
                var v = p.Id.Version;
                list.Add(new(p.Id.FullName, string.IsNullOrWhiteSpace(p.DisplayName) ? p.Id.Name : p.DisplayName, p.PublisherDisplayName, $"{v.Major}.{v.Minor}.{v.Build}", null, true, cat, why));
            }
            catch (Exception) { /* pacote quebrado: o Windows não informa os dados, então não é oferecido */ }
        return list;
    }

    bool StillThere(AppEntry a)
    {
        var parts = a.Key.Split('|', 2);
        return registry.Get(Enum.Parse<RegHive>(parts[0]), parts[1], "DisplayName") is not null;
    }

    public async Task<string> RemoveAsync(AppEntry app, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        if (app.Category == AppCategory.Protected) throw new InvalidOperationException($"{app.Name} é protegido.");
        if (app.IsStore)
        {
            progress?.Report(new(null, $"Removendo {app.Name}..."));
            var r = await new PackageManager().RemovePackageAsync(app.Key);
            if (r.ExtendedErrorCode is { } e) throw new InvalidOperationException($"{app.Name}: {r.ErrorText} {e.Message}".Trim());
            return "Removido. Para ter de volta, instale pela Microsoft Store.";
        }
        var cmd = AppRules.ParseUninstall(app.UninstallCommand) ?? throw new InvalidOperationException($"{app.Name} não informa um desinstalador.");
        if (!File.Exists(cmd.File)) throw new InvalidOperationException($"O desinstalador de {app.Name} não foi encontrado.");
        progress?.Report(new(null, $"Siga as instruções do desinstalador de {app.Name}..."));
        using (var p = Process.Start(new ProcessStartInfo(cmd.File, cmd.Args) { UseShellExecute = true }))
            if (p is not null) await p.WaitForExitAsync(ct);
        // Muitos desinstaladores continuam em outro processo; aguarda um pouco antes de conferir.
        for (int i = 0; i < 20 && StillThere(app); i++) await Task.Delay(1000, ct);
        return StillThere(app) ? "Desinstalador aberto, mas o programa ainda consta como instalado." : "Removido. Para ter de volta, baixe o instalador oficial.";
    }
}

public sealed class SimulatedAppManager(Func<IReadOnlyList<AppEntry>> source) : IAppManager
{
    readonly HashSet<string> _removed = [];
    public IReadOnlyList<AppEntry> List() => [.. source().Where(a => !_removed.Contains(a.Key))];
    public async Task<string> RemoveAsync(AppEntry app, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        if (app.Category == AppCategory.Protected) throw new InvalidOperationException($"{app.Name} é protegido.");
        progress?.Report(new(null, $"Simulando a remoção de {app.Name}..."));
        await Task.Delay(100, ct);
        _removed.Add(app.Key);
        return "Simulação: nada foi removido de verdade.";
    }
}
