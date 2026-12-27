namespace xXDyballaXx.Core;

/// <param name="IsOn">Se o recurso está ligado agora.</param>
public sealed record OptionState(bool Available, bool IsOn, string Text);

/// <summary>Uma opção de liga/desliga mostrada nas telas, com explicação, estado atual e plano de mudança.</summary>
public sealed class OptionDef
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required string Title { get; init; }
    public required string What { get; init; }
    public string Gain { get; init; } = "";
    public Risk Risk { get; init; } = Risk.Low;
    /// <summary>Estado recomendado; nulo quando não há benefício comprovado que justifique recomendar.</summary>
    public bool? Recommended { get; init; }
    public bool RequiresAdmin { get; init; }
    public string After { get; init; } = "";
    public required Func<OptionState> Read { get; init; }
    public required Func<bool, List<SettingChange>> Plan { get; init; }
    public PlannedChange PlanFor(bool on) => new(Category, $"{Title}: {(on ? "ligar" : "desligar")}", Plan(on));
}

public sealed class StartupService(IRegistryStore registry, string userFolder, string commonFolder)
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    const string StoreTasks = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    public static StartupService Real(IRegistryStore r) => new(r,
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));

    public IReadOnlyList<OptionDef> List()
    {
        var list = new List<OptionDef>();
        foreach (var (hive, run, approved, source) in new[]
        {
            (RegHive.CurrentUser, Run, "Run", "Seu usuário"), (RegHive.LocalMachine, Run, "Run", "Todos os usuários"), (RegHive.LocalMachine, Run32, "Run32", "Todos os usuários (32 bits)")
        })
            foreach (var name in registry.ValueNames(hive, run))
                if (registry.Get(hive, run, name) is { Kind: RegKind.Text } cmd && name.Length > 0)
                    list.Add(Classic(hive, approved, name, cmd.Data, source));

        foreach (var (hive, folder, source) in new[] { (RegHive.CurrentUser, userFolder, "Pasta Inicializar"), (RegHive.LocalMachine, commonFolder, "Pasta Inicializar de todos") })
            if (Directory.Exists(folder))
                foreach (var f in Directory.EnumerateFiles(folder).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    list.Add(Classic(hive, "StartupFolder", Path.GetFileName(f), f, source));

        foreach (var pkg in registry.SubKeys(RegHive.CurrentUser, StoreTasks))
            foreach (var task in registry.SubKeys(RegHive.CurrentUser, StoreTasks + "\\" + pkg))
                if (registry.Get(RegHive.CurrentUser, $@"{StoreTasks}\{pkg}\{task}", "State")?.AsInt() is { } state)
                    list.Add(Store(pkg, task, state));
        return [.. list.OrderBy(o => o.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    public int CountEnabled() => List().Count(o => o.Read() is { Available: true, IsOn: true });

    OptionDef Classic(RegHive hive, string key, string name, string command, string source)
    {
        var path = AdminPolicy.Approved + key;
        bool locked = StartupProtection.IsProtected(name);
        return new()
        {
            Id = $"{hive}|{key}|{name}", Category = "Inicialização", Title = Path.GetFileNameWithoutExtension(name) is { Length: > 0 } n && key == "StartupFolder" ? n : name,
            What = command, Gain = source, RequiresAdmin = hive == RegHive.LocalMachine, After = "Vale a partir da próxima vez que o Windows iniciar.",
            Read = () =>
            {
                var on = registry.Get(hive, path, name)?.AsBytes() is not { Length: > 0 } b || (b[0] & 1) == 0;
                return new(!locked, on, locked ? "Protegido: faz parte da Segurança do Windows" : on ? "Abre com o Windows" : "Desativado");
            },
            Plan = on => [SettingChange.Reg(hive, path, name, registry.Get(hive, path, name), RegValue.Binary(Approved(on)))]
        };
    }

    /// <summary>Mesmo formato usado pelo Gerenciador de Tarefas: a entrada original não é apagada.</summary>
    static byte[] Approved(bool on)
    {
        var b = new byte[12];
        b[0] = (byte)(on ? 2 : 3);
        if (!on) BitConverter.TryWriteBytes(b.AsSpan(4), DateTime.UtcNow.ToFileTimeUtc());
        return b;
    }

    OptionDef Store(string pkg, string task, int initial)
    {
        var path = $@"{StoreTasks}\{pkg}\{task}";
        var name = pkg.Split('_')[0];
        return new()
        {
            Id = pkg + "|" + task, Category = "Inicialização", Title = name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name, What = $"{name} ({task})", Gain = "Aplicativo da Loja",
            After = "Vale a partir da próxima vez que o Windows iniciar.",
            Read = () =>
            {
                var s = registry.Get(RegHive.CurrentUser, path, "State")?.AsInt() ?? initial;
                return new(s is >= 0 and <= 2, s is 2 or 4, s switch { 3 or 4 => "Controlado pela organização", 2 => "Abre com o Windows", _ => "Desativado" });
            },
            Plan = on => [SettingChange.Reg(RegHive.CurrentUser, path, "State", registry.Get(RegHive.CurrentUser, path, "State"), RegValue.DWord(on ? 2 : 1))]
        };
    }
}
