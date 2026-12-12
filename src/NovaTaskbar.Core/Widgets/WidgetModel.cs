using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NovaTaskbar.Core.Widgets;

[JsonConverter(typeof(TolerantWidgetKindConverter))]
public enum WidgetKind
{
    /// <summary>Faixa de mídia (o que está tocando, play/pausa).</summary>
    Media,
    /// <summary>Anéis de CPU e RAM.</summary>
    System,
    /// <summary>Download/upload por segundo.</summary>
    Network,
    /// <summary>Volume do dispositivo de saída padrão.</summary>
    Volume,
    /// <summary>Nível e estado da bateria.</summary>
    Battery,
    /// <summary>Timer de foco (Pomodoro).</summary>
    Focus,
    /// <summary>Hora e data (clique abre a semana).</summary>
    Clock,
    /// <summary>Idioma/layout do teclado (clique troca). Aparece com 2+ idiomas instalados.</summary>
    Keyboard,
    /// <summary>Periféricos conectados com bateria (fones, mouse, teclado, controle). Aparece quando há algum.</summary>
    Devices,

    // ---- Ferramentas (abrem um painel ao clicar). Inspiradas na lista de widgets do CoolDock; implementação própria.
    Clipboard, Screenshot, ColorPicker, Emoji, Converter, Calculator, Stopwatch, Timer,
    // ---- Produtividade
    Notes, Todos, Water, Posture, Progress, AnalogClock, WorldClock,
    // ---- Arquivos e acesso rápido
    Downloads, FileShelf, Bookmarks, Search, AppSwitcher, Photos,
    // ---- Sistema
    QuickToggles, VoiceMemo,
    // ---- Com internet (só com "Permitir widgets com internet" ligado)
    Weather, Calendar, Services,
    // ---- Energia (bloquear, suspender, sair, reiniciar, desligar) — para quem usa só o Dock, sem a barra do Windows
    Power,

    // ---- Ilha dinâmica (inspirada na "pílula" do Oriel; implementação própria): mostra a hora e troca sozinha
    // para o que está acontecendo — timer, foco, música.
    Island,

    // ---- Lote F (ideias do Dash to Dock; implementação própria)
    /// <summary>Lixeira: abre; menu esvazia; ícone cheio/vazio.</summary>
    Trash,
    /// <summary>Unidades removíveis (pendrives, cartões): abrir e "remover com segurança". Aparece quando há alguma.</summary>
    Drives,
    /// <summary>Todos os apps (grade do menu Iniciar com busca).</summary>
    AllApps,

    // ---- Ideias do Spaces Dock (github.com/baranskyi/omarchy-spaces-dock, MIT; implementação própria)
    /// <summary>Anéis de sistema com ícone no meio (CPU, GPU, RAM, disco) e cores de alarme; clique abre o painel do sistema.</summary>
    Stats,
    /// <summary>Brilho do monitor do Dock (DDC/CI em monitor externo, WMI no notebook).</summary>
    Brightness,
    /// <summary>Manter acordado: tela ligada / tela pode apagar / normal.</summary>
    Awake,
    /// <summary>Limites de assinatura do Claude e do Codex (sessão de 5 h por fora, semana por dentro).</summary>
    AiLimits,

    // ---- Ideias do PixelPerch (github.com/Rover1218/PixelPerch, MIT; implementação própria)
    /// <summary>Tempo de tela por app (hoje e 7 dias), só local.</summary>
    ScreenTime,
    /// <summary>Gerenciador de tarefas: apps por CPU/memória, com ✕ para encerrar.</summary>
    TaskManager,
    /// <summary>Converter arquivos (imagem, som, vídeo, PDF, documentos) — o novo arquivo fica ao lado do original.</summary>
    FileConvert,
    /// <summary>Papéis de parede por seção (Calmo, Natureza, Espaço…) e "um novo por dia".</summary>
    Wallpapers,

    // ---- Ideias do CoolDock (cooldock.app, 12/12/2026; implementação própria)
    /// <summary>Hábitos: marcar o dia, sequência e os últimos 7 dias.</summary>
    Habits,
    /// <summary>Imagem ou GIF animado escolhido pelo usuário.</summary>
    Picture,
    /// <summary>Metrônomo (BPM, compasso, tocar no ritmo).</summary>
    Metronome,
    /// <summary>Contador: clique soma, clique direito diminui.</summary>
    Clicker,
    /// <summary>Todoist: próxima tarefa, marcar como feita, adicionar rápido (internet).</summary>
    Todoist,
    /// <summary>Home Assistant: estado e liga/desliga de até 6 entidades (rede de casa ou https).</summary>
    HomeAssistant,
}

/// <summary>Forma de exibir uma métrica (CPU/RAM/rede). Inspirado nos tipos de visualização do Stat Space; desenho próprio.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WidgetStyle>))]
public enum WidgetStyle
{
    /// <summary>Anel de progresso.</summary>
    Ring,
    /// <summary>Gráfico de linha com área (histórico).</summary>
    Line,
    /// <summary>Gráfico de barras (histórico).</summary>
    Bars,
    /// <summary>Velocímetro semicircular com ponteiro.</summary>
    Gauge,
    /// <summary>Só números.</summary>
    Text,
}

/// <summary>
/// Lê <see cref="WidgetKind"/> por nome; um nome desconhecido (widget removido numa versão nova, ex. "ClaudeUsage")
/// vira um valor inválido que <see cref="WidgetSettings.Sanitize"/> descarta — sem perder o resto das configurações.
/// </summary>
public sealed class TolerantWidgetKindConverter : JsonConverter<WidgetKind>
{
    public const WidgetKind Unknown = (WidgetKind)(-1);

    public override WidgetKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => Enum.TryParse<WidgetKind>(reader.GetString(), ignoreCase: true, out var k) && Enum.IsDefined(k) ? k : Unknown,
        JsonTokenType.Number => reader.TryGetInt32(out int n) && Enum.IsDefined((WidgetKind)n) ? (WidgetKind)n : Unknown,
        _ => Unknown,
    };

    public override void Write(Utf8JsonWriter writer, WidgetKind value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

public sealed class WidgetConfig
{
    /// <summary>Conversor no próprio campo: tem prioridade sobre o JsonStringEnumConverter global das opções.</summary>
    [JsonConverter(typeof(TolerantWidgetKindConverter))]
    public WidgetKind Kind { get; set; }
    public bool Enabled { get; set; } = true;
    public WidgetStyle Style { get; set; } = WidgetStyle.Ring;
    /// <summary>Lado dos apps em que o widget fica (arrastar para o outro lado troca).</summary>
    public WidgetSide Side { get; set; } = WidgetSide.Right;
}

/// <summary>Widgets aparecem no modo Estendido, à direita dos apps, na ordem desta lista.</summary>
public sealed class WidgetSettings
{
    public List<WidgetConfig> Items { get; set; } = DefaultItems();
    public bool Clock24h { get; set; } = true;
    public bool ClockSeconds { get; set; }
    public int FocusMinutes { get; set; } = 25;
    /// <summary>Widgets que usam a internet (clima, agenda iCal, cotações, serviços). Desligado por padrão.</summary>
    public bool AllowNetwork { get; set; } = true; // 10/12/2026: o dono quis o padrão igual ao Dock dele (clima ligado)

    // ---- Ideias do Spaces Dock (10/12/2026)
    /// <summary>Widgets em pílulas separadas por família (player, sistema, controles, IA…), apps sempre no centro.</summary>
    public bool Islands { get; set; } = true;
    /// <summary>
    /// false (padrão, escolha do dono 10/12/2026) = o Dock inteiro (todas as ilhas) fica no centro da tela;
    /// true = a pílula dos apps fica sempre no centro, como no Spaces Dock.
    /// </summary>
    public bool CenterApps { get; set; }
    /// <summary>Botões ⏮ ⏯ ⏭ no player.</summary>
    public bool PlayerControls { get; set; } = true;
    /// <summary>Anéis de sistema ficam amarelos sob carga (≥ 80 %) e vermelhos no extremo (≥ 95 %). Única cor do Dock.</summary>
    public bool AlarmColors { get; set; } = true;
    public bool StatCpu { get; set; } = true;
    public bool StatGpu { get; set; } = true;
    public bool StatRam { get; set; } = true;
    public bool StatDisk { get; set; } = true;
    /// <summary>Limites de IA: lê só o login local de cada CLI e consulta o próprio provedor.</summary>
    public bool AiClaude { get; set; } = true;
    public bool AiCodex { get; set; } = true;
    /// <summary>GitHub Copilot (token do GitHub colado pelo usuário, guardado criptografado). Beta.</summary>
    public bool AiCopilot { get; set; }
    /// <summary>Gemini CLI (login local em ~/.gemini). Beta.</summary>
    public bool AiGemini { get; set; }
    /// <summary>Selos de agentes (Claude Code) no ícone do terminal.</summary>
    public bool AgentBadges { get; set; } = true;
    public AwakeMode AwakeMode { get; set; } = AwakeMode.Off;
    /// <summary>Modo que o clique direito liga (o último escolhido).</summary>
    public AwakeMode AwakeLastMode { get; set; } = AwakeMode.ScreensOn;

    // ---- Ideias do PixelPerch (11/12/2026)
    /// <summary>Avisos rápidos (volume, brilho, microfone, Caps Lock, Bluetooth, lembretes) na Ilha ou acima do Dock.</summary>
    public bool Popups { get; set; } = true;
    /// <summary>Esconde o aviso de volume/brilho do próprio Windows enquanto o Dock mostra o mesmo.</summary>
    public bool HideWindowsOsd { get; set; }
    /// <summary>Histórico da área de transferência guarda imagens também (criptografadas, até 200 MB).</summary>
    public bool ClipboardImages { get; set; } = true;
    /// <summary>Histórico guardado em disco (criptografado para esta conta do Windows). Desligado = só nesta sessão.</summary>
    public bool ClipboardKeep { get; set; } = true;
    /// <summary>Conta o tempo de tela por app (só nomes e minutos; nunca sai do PC).</summary>
    public bool ScreenTimeOn { get; set; } = true;
    /// <summary>Espaço sobre um arquivo no Explorador abre a prévia.</summary>
    public bool QuickLook { get; set; } = true;
    /// <summary>Procura versões novas no GitHub (a cada 6 h). Nada é instalado sem o clique em "Atualizar".</summary>
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Papel de parede novo todo dia (imagem do dia do Bing).</summary>
    public bool DailyWallpaper { get; set; }
    /// <summary>Ilha dinâmica presa no topo da tela (estilo notch), além do Dock.</summary>
    public bool IslandOnTop { get; set; }
    /// <summary>Número de avisos pendentes no ícone de cada app (lido da central de notificações do Windows). Beta.</summary>
    public bool NotificationBadges { get; set; }

    /// <summary>Quantos anéis o widget Stats mostra.</summary>
    [JsonIgnore]
    public int StatCount => Math.Max(1, (StatCpu ? 1 : 0) + (StatGpu ? 1 : 0) + (StatRam ? 1 : 0) + (StatDisk ? 1 : 0));
    [JsonIgnore]
    public int AiCount => Math.Max(1, (AiClaude ? 1 : 0) + (AiCodex ? 1 : 0) + (AiCopilot ? 1 : 0) + (AiGemini ? 1 : 0));

    /// <summary>
    /// Padrão de fábrica = o Dock do dono do app (22/11/2026, atualizado em 24/11/2026): ordem, ligados e estilos. Tipos fora da lista
    /// (novos em versões futuras) entram no fim, desligados.
    /// </summary>
    private static readonly (WidgetKind Kind, bool On, WidgetStyle Style, WidgetSide Side)[] Factory =
    [
        // 10/12/2026 (noite): cópia exata do Dock do dono — ordem, ligados, estilos e lado de cada widget (ilhas).
        (WidgetKind.Media, true, WidgetStyle.Ring, WidgetSide.Left), (WidgetKind.AllApps, true, WidgetStyle.Ring, WidgetSide.Left), (WidgetKind.System, false, WidgetStyle.Text, WidgetSide.Right),
        (WidgetKind.AiLimits, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Clipboard, true, WidgetStyle.Ring, WidgetSide.Left), (WidgetKind.Calculator, true, WidgetStyle.Ring, WidgetSide.Left),
        (WidgetKind.Battery, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Photos, true, WidgetStyle.Ring, WidgetSide.Left), (WidgetKind.Downloads, true, WidgetStyle.Ring, WidgetSide.Left),
        (WidgetKind.Focus, true, WidgetStyle.Ring, WidgetSide.Left), (WidgetKind.Devices, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Stats, true, WidgetStyle.Ring, WidgetSide.Left),
        (WidgetKind.Screenshot, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.ColorPicker, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Emoji, false, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Converter, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Network, true, WidgetStyle.Bars, WidgetSide.Left), (WidgetKind.Stopwatch, false, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Timer, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Notes, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.AppSwitcher, true, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Trash, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Todos, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Water, false, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Posture, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Progress, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Keyboard, true, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.WorldClock, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Weather, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.FileShelf, false, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Bookmarks, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Search, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Brightness, true, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Volume, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.QuickToggles, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.VoiceMemo, false, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Awake, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Calendar, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Services, false, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.AnalogClock, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Island, false, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Clock, true, WidgetStyle.Ring, WidgetSide.Right),
        (WidgetKind.Drives, true, WidgetStyle.Ring, WidgetSide.Right), (WidgetKind.Power, true, WidgetStyle.Ring, WidgetSide.Right),
    ];

    /// <summary>Ligados para quem instala do zero (padrão de fábrica). Os demais ficam disponíveis em Configurações.</summary>
    public static bool DefaultEnabled(WidgetKind kind)
    {
        foreach (var f in Factory) if (f.Kind == kind) return f.On;
        return false;
    }

    /// <summary>Widgets que dependem da internet.</summary>
    public static bool NeedsNetwork(WidgetKind kind) => kind is WidgetKind.Weather or WidgetKind.Calendar or WidgetKind.Services or WidgetKind.Todoist or WidgetKind.HomeAssistant;
    /// <summary>
    /// Widgets contextuais só aparecem quando há algo a mostrar: música tocando, bateria (notebook),
    /// 2+ idiomas de teclado, periféricos com bateria.
    /// </summary>
    public static bool IsContextual(WidgetKind kind) => kind is WidgetKind.Media or WidgetKind.Battery or WidgetKind.Keyboard or WidgetKind.Devices or WidgetKind.Drives
        or WidgetKind.Brightness; // brilho: só com monitor que aceita DDC/CI ou tela de notebook

    public static List<WidgetConfig> DefaultItems()
    {
        var list = Factory.Select(f => new WidgetConfig { Kind = f.Kind, Enabled = f.On, Side = f.Side, Style = Styles(f.Kind).Contains(f.Style) || Styles(f.Kind).Count == 0 ? f.Style : DefaultStyle(f.Kind) }).ToList();
        foreach (var k in Enum.GetValues<WidgetKind>())
            if (!list.Any(i => i.Kind == k)) list.Add(new WidgetConfig { Kind = k, Enabled = false, Style = DefaultStyle(k) });
        return list;
    }

    /// <summary>Estilos que cada widget suporta (o primeiro é o padrão). Vazio = sem escolha.</summary>
    public static IReadOnlyList<WidgetStyle> Styles(WidgetKind kind) => kind switch
    {
        WidgetKind.System => [WidgetStyle.Ring, WidgetStyle.Line, WidgetStyle.Bars, WidgetStyle.Gauge, WidgetStyle.Text],
        WidgetKind.Network => [WidgetStyle.Line, WidgetStyle.Bars, WidgetStyle.Text],
        _ => [],
    };

    public static WidgetStyle DefaultStyle(WidgetKind kind) => Styles(kind) is { Count: > 0 } s ? s[0] : WidgetStyle.Ring;

    public WidgetStyle StyleOf(WidgetKind kind) => Items.FirstOrDefault(i => i.Kind == kind)?.Style ?? DefaultStyle(kind);

    /// <summary>Remove duplicados/inválidos e acrescenta (desligados) os tipos que faltarem.</summary>
    public List<string> Sanitize()
    {
        var issues = new List<string>();
        Items ??= DefaultItems();
        var seen = new HashSet<WidgetKind>();
        var clean = new List<WidgetConfig>();
        foreach (var w in Items)
        {
            if (w is null || !Enum.IsDefined(w.Kind)) { issues.Add("widget inválido removido"); continue; }
            if (!seen.Add(w.Kind)) { issues.Add($"widget duplicado removido: {w.Kind}"); continue; }
            var styles = Styles(w.Kind);
            if (!Enum.IsDefined(w.Style) || (styles.Count > 0 && !styles.Contains(w.Style)))
            {
                if (styles.Count > 0) issues.Add($"estilo {w.Style} inválido para {w.Kind}");
                w.Style = DefaultStyle(w.Kind);
            }
            clean.Add(w);
        }
        foreach (var k in Enum.GetValues<WidgetKind>())
            if (!seen.Contains(k)) clean.Add(new WidgetConfig { Kind = k, Enabled = IsContextual(k) && DefaultEnabled(k), Style = DefaultStyle(k) }); // contextuais já se escondem sozinhos
        Items = clean;
        foreach (var w in Items) if (!Enum.IsDefined(w.Side)) { issues.Add($"lado inválido para {w.Kind}"); w.Side = WidgetSide.Right; }
        if (!Enum.IsDefined(AwakeMode)) AwakeMode = AwakeMode.Off;
        if (!Enum.IsDefined(AwakeLastMode) || AwakeLastMode == AwakeMode.Off) AwakeLastMode = AwakeMode.ScreensOn;
        if (FocusMinutes is < 1 or > 180) { issues.Add($"focusMinutes {FocusMinutes} fora de 1–180"); FocusMinutes = Math.Clamp(FocusMinutes, 1, 180); }
        return issues;
    }

    /// <summary>
    /// Liga uma vez os widgets novos (ideias do Spaces Dock) no Dock de quem atualiza: player à esquerda, limites de IA e
    /// anéis de sistema no lugar do CPU/RAM antigo, brilho e "manter acordado" junto do volume. Tudo pode ser desfeito em Configurações.
    /// </summary>
    public void SeedSpacesDock()
    {
        Sanitize();
        WidgetConfig Get(WidgetKind k) => Items.First(i => i.Kind == k);
        void MoveAfter(WidgetKind kind, WidgetKind anchor)
        {
            var w = Get(kind);
            Items.Remove(w);
            Items.Insert(Items.IndexOf(Get(anchor)) + 1, w);
        }
        Get(WidgetKind.Media).Side = WidgetSide.Left;
        var system = Get(WidgetKind.System);
        Get(WidgetKind.Stats).Enabled = true;
        Get(WidgetKind.AiLimits).Enabled = true;
        Get(WidgetKind.Brightness).Enabled = true;
        Get(WidgetKind.Awake).Enabled = true;
        MoveAfter(WidgetKind.Stats, WidgetKind.System);
        MoveAfter(WidgetKind.AiLimits, WidgetKind.System);
        MoveAfter(WidgetKind.Brightness, WidgetKind.Volume);
        MoveAfter(WidgetKind.Awake, WidgetKind.Brightness);
        if (system.Enabled) system.Enabled = false; // os anéis novos mostram CPU e RAM (com GPU e disco)
    }

    /// <summary>Largura de cada widget em "vagas" de ícone (o tamanho acompanha o tamanho dos ícones).</summary>
    /// <summary>Largura do widget de periféricos: um anel por aparelho (até <see cref="MaxDevicesShown"/>).</summary>
    public static double DevicesWidth(int count) => 0.15 + 0.95 * Math.Clamp(count, 1, MaxDevicesShown);
    public const int MaxDevicesShown = 3;

    public double WidthInSlots(WidgetKind kind) => kind switch
    {
        WidgetKind.Media => PlayerControls ? 4.6 : 3.2,
        WidgetKind.Stats => 0.15 + 0.95 * StatCount,
        WidgetKind.AiLimits => 0.15 + 0.95 * AiCount,
        WidgetKind.System => StyleOf(kind) is WidgetStyle.Line or WidgetStyle.Bars ? 2.6 : 1.9,
        WidgetKind.Network => StyleOf(kind) == WidgetStyle.Text ? 1.9 : 2.6,
        WidgetKind.Volume => 1.0,
        WidgetKind.Battery => 1.5,
        WidgetKind.Focus => 1.0,
        WidgetKind.Clock => ClockSeconds ? 2.3 : 1.9,
        WidgetKind.Keyboard => 1.0,
        WidgetKind.Devices => DevicesWidth(1),
        WidgetKind.WorldClock => 2.4,
        WidgetKind.Weather => 1.7,
        WidgetKind.Calendar => 2.8,
        WidgetKind.Services => 1.9,
        WidgetKind.Island => 3.6,
        WidgetKind.ScreenTime => 1.0,
        WidgetKind.Picture => 1.6,
        WidgetKind.Todoist => 2.6,
        _ => 1,
    };
}

/// <summary>O que a ilha dinâmica está mostrando.</summary>
public enum IslandMode { Clock, Media, Focus, Timer, Osd }

/// <summary>Regras puras da ilha dinâmica (testáveis).</summary>
public static class IslandRules
{
    /// <summary>Quanto tempo o aviso "terminou" (timer/foco) fica na ilha antes de voltar ao normal.</summary>
    public static readonly TimeSpan DoneHold = TimeSpan.FromSeconds(10);
    /// <summary>Música pausada continua na ilha por este tempo (dá para retomar pelo Dock).</summary>
    public static readonly TimeSpan PauseGrace = TimeSpan.FromSeconds(8);

    /// <summary>Prioridade: timer &gt; foco &gt; música &gt; hora (o mais urgente primeiro).</summary>
    public static IslandMode Pick(bool timerActive, bool focusActive, bool mediaActive) =>
        timerActive ? IslandMode.Timer : focusActive ? IslandMode.Focus : mediaActive ? IslandMode.Media : IslandMode.Clock;

    /// <summary>Contagem (timer/foco) conta como ativa enquanto corre ou até <see cref="DoneHold"/> depois de terminar.</summary>
    public static bool CountdownActive(bool running, DateTime? doneAt, DateTime now) =>
        running || (doneAt is { } d && now - d < DoneHold);

    /// <summary>Música aparece tocando ou até <see cref="PauseGrace"/> depois de pausar.</summary>
    public static bool MediaActive(bool hasSession, bool playing, DateTime lastPlayingUtc, DateTime nowUtc) =>
        hasSession && (playing || nowUtc - lastPlayingUtc < PauseGrace);

    /// <summary>"mm:ss" ou "h:mm:ss" (sem frações; arredonda para cima para não mostrar 00:00 antes do fim).</summary>
    public static string Countdown(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        long s = (long)Math.Ceiling(left.TotalSeconds);
        return s >= 3600 ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
    }
}

/// <summary>Uso de CPU a partir de GetSystemTimes (o tempo de kernel inclui o ocioso).</summary>
public static class CpuUsage
{
    public readonly record struct Sample(ulong Idle, ulong Kernel, ulong User);

    /// <returns>0..100, ou null se não houver tempo decorrido.</returns>
    public static double? Percent(Sample previous, Sample current)
    {
        if (current.Idle < previous.Idle || current.Kernel < previous.Kernel || current.User < previous.User) return null;
        double idle = current.Idle - previous.Idle;
        double total = (current.Kernel - previous.Kernel) + (current.User - previous.User);
        if (total <= 0) return null;
        return Math.Clamp((total - idle) / total * 100.0, 0, 100);
    }
}

/// <summary>Taxa (bytes/s) entre duas leituras de contador; contador zerado/reiniciado → 0.</summary>
public static class Rate
{
    public static double PerSecond(long previousBytes, long currentBytes, TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero || currentBytes < previousBytes) return 0;
        return (currentBytes - previousBytes) / elapsed.TotalSeconds;
    }

    /// <summary>"0 B/s", "850 KB/s", "1,2 MB/s" (cultura pt-BR por padrão).</summary>
    public static string Format(double bytesPerSecond, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.GetCultureInfo("pt-BR");
        if (bytesPerSecond < 1) return "0 B/s";
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
        int u = 0;
        double v = bytesPerSecond;
        while (v >= 1000 && u < units.Length - 1) { v /= 1024; u++; }
        string num = v >= 100 || u == 0 ? v.ToString("0", culture) : v.ToString("0.0", culture);
        return $"{num} {units[u]}";
    }
}

/// <summary>Timer de foco (Pomodoro) — máquina de estados pura, com o relógio injetado.</summary>
public sealed class FocusTimer
{
    private DateTime _endsAt;
    private TimeSpan _remainingWhenPaused;

    public FocusTimer(TimeSpan duration) { Duration = duration; _remainingWhenPaused = duration; }

    public enum State { Idle, Running, Paused, Finished }

    public TimeSpan Duration { get; private set; }
    public State Current { get; private set; } = State.Idle;

    public void SetDuration(TimeSpan d)
    {
        Duration = d;
        if (Current is State.Idle or State.Finished) { _remainingWhenPaused = d; Current = State.Idle; }
    }

    public void Start(DateTime now)
    {
        if (Current == State.Running) return;
        if (Current is State.Idle or State.Finished) _remainingWhenPaused = Duration;
        _endsAt = now + _remainingWhenPaused;
        Current = State.Running;
    }

    public void Pause(DateTime now)
    {
        if (Current != State.Running) return;
        _remainingWhenPaused = Remaining(now);
        Current = State.Paused;
    }

    public void Toggle(DateTime now)
    {
        if (Current == State.Running) Pause(now); else Start(now);
    }

    public void Reset()
    {
        Current = State.Idle;
        _remainingWhenPaused = Duration;
    }

    /// <summary>Atualiza o estado; retorna true no instante em que termina.</summary>
    public bool Tick(DateTime now)
    {
        if (Current != State.Running || now < _endsAt) return false;
        Current = State.Finished;
        _remainingWhenPaused = TimeSpan.Zero;
        return true;
    }

    public TimeSpan Remaining(DateTime now) => Current switch
    {
        State.Running => _endsAt > now ? _endsAt - now : TimeSpan.Zero,
        State.Finished => TimeSpan.Zero,
        _ => _remainingWhenPaused,
    };

    /// <summary>Fração restante 1→0 (para o anel).</summary>
    public double Fraction(DateTime now) => Duration <= TimeSpan.Zero ? 0 : Remaining(now).TotalSeconds / Duration.TotalSeconds;

    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
}

public static class DockCalendar
{
    /// <summary>Os 7 dias da semana que contém <paramref name="day"/>, começando em <paramref name="firstDay"/>.</summary>
    public static DateOnly[] WeekOf(DateOnly day, DayOfWeek firstDay)
    {
        int diff = ((int)day.DayOfWeek - (int)firstDay + 7) % 7;
        var start = day.AddDays(-diff);
        return Enumerable.Range(0, 7).Select(start.AddDays).ToArray();
    }

    public static string Time(DateTime t, bool h24, bool seconds, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.GetCultureInfo("pt-BR");
        string fmt = (h24 ? "HH:mm" : "h:mm") + (seconds ? ":ss" : "") + (h24 ? "" : " tt");
        return t.ToString(fmt, h24 ? culture : CultureInfo.InvariantCulture);
    }
}

/// <summary>Histórico circular de amostras de tamanho fixo (mais antiga → mais recente).</summary>
public sealed class History
{
    private readonly double[] _buf;
    private int _start, _count;

    public History(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _buf = new double[capacity];
    }

    public int Capacity => _buf.Length;
    public int Count => _count;
    public double this[int i] => (uint)i < (uint)_count ? _buf[(_start + i) % _buf.Length] : throw new ArgumentOutOfRangeException(nameof(i));
    public double Last => _count == 0 ? 0 : this[_count - 1];

    public void Add(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) value = 0;
        if (_count < _buf.Length) { _buf[(_start + _count) % _buf.Length] = value; _count++; }
        else { _buf[_start] = value; _start = (_start + 1) % _buf.Length; }
    }

    public double Max()
    {
        double m = 0;
        for (int i = 0; i < _count; i++) m = Math.Max(m, this[i]);
        return m;
    }

    /// <summary>Escala "agradável" para taxas: o próximo 1/2/5 × 10ⁿ acima do máximo (mínimo <paramref name="floor"/>).</summary>
    public double NiceMax(double floor)
    {
        double max = Math.Max(Max(), floor);
        double p = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (var k in new[] { 1.0, 2.0, 5.0, 10.0 })
            if (k * p >= max) return k * p;
        return 10 * p;
    }
}

/// <summary>Tipo de periférico (decide o ícone).</summary>
public enum PeripheralKind { Headphones, Mouse, Keyboard, Gamepad, Phone, Pen, Other }

/// <summary>Periférico conectado com nível de bateria conhecido.</summary>
public readonly record struct PeripheralBattery(string Name, int Percent, PeripheralKind Kind);

/// <summary>Classifica e ordena periféricos. Regras puras (testáveis); a leitura real fica em NovaTaskbar.Windows.</summary>
public static class Peripherals
{
    /// <summary>
    /// Tipo a partir de (em ordem): aparência BLE (GAP Appearance), classe Bluetooth clássica (CoD maior/menor) e nome.
    /// </summary>
    public static PeripheralKind Classify(string? name, int? codMajor = null, int? codMinor = null, int? leAppearance = null)
    {
        if (leAppearance is { } a)
        {
            switch (a)
            {
                case 0x03C1: return PeripheralKind.Keyboard;
                case 0x03C2: return PeripheralKind.Mouse;
                case 0x03C3 or 0x03C4: return PeripheralKind.Gamepad;
                case 0x03C7: return PeripheralKind.Pen;
            }
            int category = a >> 6;
            if (category is 0x25 or 0x0F && a is >= 0x0940 and <= 0x097F) return PeripheralKind.Headphones; // fones/earbuds
            if (category == 0x01) return PeripheralKind.Phone;
        }
        if (codMajor is { } major)
        {
            if (major == 4) return PeripheralKind.Headphones;                 // áudio/vídeo
            if (major == 2) return PeripheralKind.Phone;
            if (major == 5 && codMinor is { } minor)                          // periférico: bits 6–7 = teclado/apontador
            {
                bool kb = (minor & 0x10) != 0, mouse = (minor & 0x20) != 0;    // minor já sem os 2 bits de formato
                if (mouse && !kb) return PeripheralKind.Mouse;
                if (kb) return PeripheralKind.Keyboard;
                if ((minor & 0x0F) is 1 or 2) return PeripheralKind.Gamepad;   // joystick/gamepad
            }
        }
        string n = (name ?? "").ToLowerInvariant();
        if (Has(n, "mouse", "mx master", "trackpad")) return PeripheralKind.Mouse;
        if (Has(n, "keyboard", "teclado", "keys")) return PeripheralKind.Keyboard;
        if (Has(n, "controller", "gamepad", "xbox", "dualsense", "dualshock", "joy-con", "controle")) return PeripheralKind.Gamepad;
        if (Has(n, "buds", "airpods", "headphone", "headset", "earbud", "fone", "wh-", "wf-", "jbl", "beats", "speaker", "caixa")) return PeripheralKind.Headphones;
        if (Has(n, "pen", "caneta", "stylus")) return PeripheralKind.Pen;
        if (Has(n, "phone", "iphone", "galaxy", "pixel", "celular")) return PeripheralKind.Phone;
        return PeripheralKind.Other;
    }

    /// <summary>Remove duplicados (mesmo nome) e ordena: bateria mais baixa primeiro (o que precisa carregar).</summary>
    public static IReadOnlyList<PeripheralBattery> Normalize(IEnumerable<PeripheralBattery> items) =>
        items.Where(p => !string.IsNullOrWhiteSpace(p.Name) && p.Percent is >= 0 and <= 100)
             .GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase)
             .Select(g => g.OrderBy(p => p.Percent).First() with { Name = g.Key })
             .OrderBy(p => p.Percent).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
             .ToList();

    /// <summary>Nível que pede recarga: vermelho abaixo de 20 %, laranja até 40 %.</summary>
    public static int Severity(int percent) => percent < 20 ? 2 : percent <= 40 ? 1 : 0;

    private static bool Has(string s, params string[] keys) => keys.Any(k => s.Contains(k, StringComparison.Ordinal));
}

/// <summary>Idioma de teclado (HKL do Windows reduzido ao que a UI precisa).</summary>
public readonly record struct KeyboardLanguage(IntPtr Handle, int LangId, string Code, string Name);

public static class KeyboardLanguages
{
    /// <summary>Código curto ("PT", "EN"); repete o idioma com sufixo quando há dois layouts do mesmo idioma ("EN", "EN2").</summary>
    public static IReadOnlyList<KeyboardLanguage> Describe(IEnumerable<IntPtr> layouts)
    {
        var result = new List<KeyboardLanguage>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var h in layouts)
        {
            int lang = (int)((long)h & 0xFFFF);
            string code = "??", name = $"Idioma 0x{lang:X4}";
            try
            {
                var ci = System.Globalization.CultureInfo.GetCultureInfo(lang);
                code = ci.TwoLetterISOLanguageName.ToUpperInvariant();
                name = ci.TextInfo.ToTitleCase(ci.NativeName);
            }
            catch (System.Globalization.CultureNotFoundException) { }
            catch (ArgumentException) { }
            int n = seen.TryGetValue(code, out var c) ? c + 1 : 1;
            seen[code] = n;
            result.Add(new KeyboardLanguage(h, lang, n == 1 ? code : code + n, name));
        }
        return result;
    }

    /// <summary>Próximo idioma da lista (circular).</summary>
    public static KeyboardLanguage? Next(IReadOnlyList<KeyboardLanguage> all, IntPtr current, int direction = 1)
    {
        if (all.Count == 0) return null;
        int i = -1;
        for (int k = 0; k < all.Count; k++) if (all[k].Handle == current) { i = k; break; }
        int next = ((i < 0 ? 0 : i + Math.Sign(direction == 0 ? 1 : direction)) % all.Count + all.Count) % all.Count;
        return all[next];
    }
}
