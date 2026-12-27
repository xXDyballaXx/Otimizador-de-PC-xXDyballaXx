namespace xXDyballaXx.Core;

/// <summary>Valor do registro por trás de uma opção. On/Off nulos significam "apagar o valor" (volta ao padrão do Windows).</summary>
public sealed record RegSwitch(RegHive Hive, string Path, string Name, int? On, int? Off, bool DefaultOn)
{
    public bool IsOn(RegValue? v) => v?.AsInt() is { } i ? (Off is { } off ? i != off : i == On) : DefaultOn;
}

public static class TweakCatalog
{
    const string Cv = @"Software\Microsoft\Windows\CurrentVersion\";
    const string Cdm = Cv + "ContentDeliveryManager";

    public static OptionDef FromRegistry(IRegistryStore r, string category, string id, string title, string what, string gain, Risk risk, bool? recommended, RegSwitch[] values, string after = "") => new()
    {
        Id = id, Category = category, Title = title, What = what, Gain = gain, Risk = risk, Recommended = recommended, After = after,
        RequiresAdmin = values.Any(v => v.Hive == RegHive.LocalMachine),
        Read = () =>
        {
            var now = values.Select(v => (Def: v, Val: r.Get(v.Hive, v.Path, v.Name))).ToList();
            if (now.Any(x => x.Val is not null && x.Val.Kind != RegKind.DWord)) return new(false, false, "Valor inesperado no Windows; não será alterado");
            int on = now.Count(x => x.Def.IsOn(x.Val));
            var text = on == 0 ? "Desligado" : on == now.Count ? "Ligado" : "Ligado em parte";
            return new(true, on > 0, now.All(x => x.Val is null) ? text + " (padrão do Windows)" : text);
        },
        Plan = on => [.. values.Select(v => SettingChange.Reg(v.Hive, v.Path, v.Name, r.Get(v.Hive, v.Path, v.Name), (on ? v.On : v.Off) is { } n ? RegValue.DWord(n) : null)).Where(c => !Equals(c.Old, c.New))]
    };

    static RegSwitch User(string path, string name, int on = 1, int off = 0, bool def = true) => new(RegHive.CurrentUser, path, name, on, off, def);

    public static IReadOnlyList<OptionDef> Performance(IRegistryStore r, ISystemControls sys)
    {
        const string cat = "Desempenho";
        return
        [
            FromRegistry(r, cat, "game-mode", "Modo de Jogo do Windows", "Dá prioridade ao jogo e evita que o Windows Update instale drivers ou reinicie durante a partida.",
                "Ganho esperado: jogo mais estável quando há programas abertos. Raramente aumenta o FPS máximo.", Risk.Low, true, [User(@"Software\Microsoft\GameBar", "AutoGameModeEnabled")]),
            FromRegistry(r, cat, "background-recording", "Gravação em segundo plano do Xbox", "Grava o jogo o tempo todo para você salvar o que acabou de acontecer.",
                "Ganho esperado ao desligar: alivia placa de vídeo, processador e disco enquanto joga. Você perde só o \"gravar o que aconteceu\".", Risk.Low, false, [User(Cv + "GameDVR", "HistoricalCaptureEnabled", def: false)]),
            FromRegistry(r, cat, "game-capture", "Capturas da Xbox Game Bar", "Permite gravar vídeos com Win+Alt+R.",
                "Ganho esperado ao desligar: pequeno ou nenhum se você não estiver gravando.", Risk.Low, null, [User(Cv + "GameDVR", "AppCaptureEnabled"), User(@"System\GameConfigStore", "GameDVR_Enabled")]),
            Hags(r, sys),
            FromRegistry(r, cat, "transparency", "Transparência das janelas", "Efeito translúcido na barra de tarefas e nos menus.",
                "Ganho esperado ao desligar: pequeno no uso do Windows; em jogos de tela cheia, quase nenhum.", Risk.Low, null, [User(Cv + @"Themes\Personalize", "EnableTransparency")]),
            new()
            {
                Id = "animations", Category = cat, Title = "Animações do Windows", What = "Movimentos ao abrir janelas e menus.",
                Gain = "Ganho esperado ao desligar: o Windows parece responder mais rápido. Não muda o FPS.",
                Read = () => { var on = sys.AnimationsEnabled(); return new(true, on, on ? "Ligado" : "Desligado"); },
                Plan = on => [SettingChange.Anim(sys.AnimationsEnabled(), on)]
            },
            FromRegistry(r, cat, "background-apps", "Aplicativos da Loja em segundo plano", "Deixa aplicativos da Loja trabalharem sem estar abertos. Desligar vale para todos os usuários e pode atrasar notificações, alarmes e a conexão com o celular.",
                "Ganho esperado ao desligar: um pouco de memória livre. Não afeta programas comuns, como Steam e navegadores.", Risk.Medium, null,
                [new(RegHive.LocalMachine, AdminPolicy.AppPrivacy, "LetAppsRunInBackground", null, 2, true)], "Vale por completo depois de reiniciar."),
        ];
    }

    static OptionDef Hags(IRegistryStore r, ISystemControls sys) => new()
    {
        Id = "hags", Category = "Desempenho", Title = "Agendamento de GPU por hardware", RequiresAdmin = true, Risk = Risk.Medium, After = "Só vale depois de reiniciar o PC.",
        What = "A placa de vídeo organiza a própria fila de trabalho, em vez do processador.",
        Gain = "Ganho esperado: varia conforme a placa e o jogo; pode ser nenhum ou até piorar. Teste antes e depois.",
        Read = () =>
        {
            var h = sys.Hags();
            var saved = r.Get(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode")?.AsInt();
            if (h.Supported != true) return new(false, h.Enabled, h.Supported == false ? "Indisponível: a placa ou o driver não oferece suporte" : "Indisponível: o driver não informou se há suporte");
            var wanted = saved is { } s ? s == 2 : h.Enabled;
            return new(true, wanted, wanted == h.Enabled ? (h.Enabled ? "Ligado" : "Desligado") : (wanted ? "Será ligado" : "Será desligado") + " quando o PC reiniciar");
        },
        Plan = on => [SettingChange.Reg(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode", r.Get(RegHive.LocalMachine, AdminPolicy.GraphicsDrivers, "HwSchMode"), RegValue.DWord(on ? 2 : 1))]
    };

    public static IReadOnlyList<OptionDef> Privacy(IRegistryStore r)
    {
        const string cat = "Privacidade";
        OptionDef P(string id, string title, string what, string gain, bool? rec, RegSwitch[] v, string after = "") => FromRegistry(r, cat, id, title, what, gain, Risk.Low, rec, v, after);
        return
        [
            P("ad-id", "Identificador de anúncios", "Código que os aplicativos usam para mostrar anúncios conforme o seu uso.", "Ganho esperado ao desligar: anúncios menos personalizados. A quantidade não muda.", false,
                [User(Cv + "AdvertisingInfo", "Enabled")]),
            P("start-suggestions", "Sugestões no menu Iniciar", "Aplicativos promovidos e recomendações de instalação no menu Iniciar.", "Ganho esperado ao desligar: menu mais limpo e sem aplicativos sugeridos.", false,
                [User(Cdm, "SubscribedContent-338388Enabled"), User(Cdm, "SystemPaneSuggestionsEnabled"), User(Cdm, "SilentInstalledAppsEnabled"), User(Cv + @"Explorer\Advanced", "Start_IrisRecommendations")]),
            P("tips", "Dicas e boas-vindas do Windows", "Notificações com dicas, novidades e pedidos para terminar a configuração.", "Ganho esperado ao desligar: menos interrupções.", false,
                [User(Cdm, "SubscribedContent-338389Enabled"), User(Cdm, "SubscribedContent-310093Enabled"), User(Cdm, "SoftLandingEnabled"), User(Cv + "UserProfileEngagement", "ScoobeSystemSettingEnabled")]),
            P("settings-suggestions", "Sugestões no aplicativo Configurações", "Conteúdo promovido dentro das Configurações.", "Ganho esperado ao desligar: menos distrações.", false,
                [User(Cdm, "SubscribedContent-338393Enabled"), User(Cdm, "SubscribedContent-353694Enabled"), User(Cdm, "SubscribedContent-353696Enabled")]),
            P("explorer-ads", "Avisos promocionais no Explorador", "Ofertas de serviços como o OneDrive no Explorador de Arquivos. Desligar também oculta alguns avisos de sincronização.", "Ganho esperado ao desligar: menos distrações.", null,
                [User(Cv + @"Explorer\Advanced", "ShowSyncProviderNotifications")]),
            P("tailored", "Experiências personalizadas", "A Microsoft usa dados de diagnóstico para adaptar dicas e anúncios.", "Ganho esperado ao desligar: mais privacidade.", false,
                [User(Cv + "Privacy", "TailoredExperiencesWithDiagnosticDataEnabled")]),
            P("speech", "Reconhecimento de fala online", "Envia sua voz à Microsoft para transcrição. Sem ele, a digitação por voz (Win+H) para de funcionar.", "Ganho esperado ao desligar: mais privacidade.", null,
                [User(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", def: false)]),
            P("feedback", "Pedidos de opinião", "Janelas do Windows perguntando o que você acha.", "Ganho esperado ao desligar: menos interrupções.", null,
                [new(RegHive.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", null, 0, true)]),
            P("widgets", "Widgets", "Painel de notícias e clima na barra de tarefas. Desligar vale para todos os usuários.", "Ganho esperado ao desligar: um pouco de memória livre e menos conteúdo da internet.", null,
                [new(RegHive.LocalMachine, AdminPolicy.Dsh, "AllowNewsAndInterests", null, 0, true)], "Pode ser preciso reiniciar o PC."),
            P("telemetry", "Dados de diagnóstico opcionais", "Informações extras de uso enviadas à Microsoft. Os dados obrigatórios continuam. As Configurações mostrarão que a opção é gerenciada. Não desligue se você participa do Windows Insider: ele exige esses dados.",
                "Ganho esperado ao desligar: mais privacidade. Não muda o desempenho.", null,
                [new(RegHive.LocalMachine, AdminPolicy.DataCollection, "AllowTelemetry", null, 1, true)], "Vale depois de reiniciar."),
        ];
    }
}
