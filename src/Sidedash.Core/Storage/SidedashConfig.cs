using Sidedash.Core.Lights;

namespace Sidedash.Core.Storage;

public sealed record SidedashConfig
{
    public double Latitude { get; init; } = 40.7128;
    public double Longitude { get; init; } = -74.0060;
    public string TimeZone { get; init; } = "America/New_York";
    public string MonitorName { get; init; } = "YOUR_MONITOR_EDID";

    public string EarningsUrl { get; init; } = "";
    public string HaBaseUrl { get; init; } = "http://homeassistant.local:8123";

    public IReadOnlyList<LightTarget> LightTargets { get; init; } =
    [
        new("All", "light.all_lights"),
        new("Room", "light.room_lights"),
        new("Nook", "light.nook_lights"),
        new("PC", "light.pc_lighting"),
    ];

    public IReadOnlyList<SceneButton> Scenes { get; init; } =
    [
        new("Bright", "scene.bright"),
        new("Warm", "scene.warm_evening"),
        new("Gaming", "scene.gaming"),
        new("Movie", "scene.movie"),
        new("Night", "scene.night"),
    ];

    public IReadOnlyList<string> RepoRoots { get; init; } =
        [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents")];

    public int RepoDepth { get; init; } = 3;

    public string SunshadeOnHotkey { get; init; } = "";
    public string SunshadeOffHotkey { get; init; } = "Ctrl+Alt+Shift+F11";

    public int FocusMinutes { get; init; } = 25;
    public string? FocusScene { get; init; }

    public int WeatherIntervalSec { get; init; } = 300;
    public int EarningsIntervalSec { get; init; } = 60;
    public int CanvasIntervalSec { get; init; } = 1800;
    public int LightsIntervalSec { get; init; } = 30;
    public int ReposIntervalSec { get; init; } = 600;
    public int PcIntervalSec { get; init; } = 10;
    public int RemindersIntervalSec { get; init; } = 300;

    /// <summary>Local hour (in <see cref="TimeZone"/>) of the daily "Today" phone push; sent later the same day if missed.</summary>
    public int PushHour { get; init; } = 8;

    /// <summary>Substrings identifying headset playback endpoints for CoreAudio output toggling.</summary>
    public IReadOnlyList<string> AudioHeadsetMatches { get; init; } = ["Headset", "Headphones"];

    /// <summary>Preferred speaker/monitor playback endpoint substrings when toggling away from a headset.</summary>
    public IReadOnlyList<string> AudioSpeakerMatches { get; init; } = ["Speakers", "Monitor", "Realtek"];

    /// <summary>Virtual or secondary playback endpoint substrings to skip when toggling default audio output.</summary>
    public IReadOnlyList<string> AudioIgnoredMatches { get; init; } =
    [
        "Steam Streaming",
        "AudioRelay",
        "NVIDIA Broadcast",
        "Oculus",
        "Virtual Desktop",
    ];

    /// <summary>When true, the top-right card opens on the 2-page Emulated Stream Deck (click '$' to peek Earnings).</summary>
    public bool DeckDefaultView { get; init; } = true;

    /// <summary>Optional local HTTP bridge base URL (e.g. "http://127.0.0.1:16086") serving /api/deck-state and /api/deck-action.</summary>
    public string DeckBridgeBaseUrl { get; init; } = "";

    /// <summary>Global hotkey sent by the Deck "QuickRec" tile (empty disables).</summary>
    public string QuickRecHotkey { get; init; } = "Ctrl+Alt+R";

    /// <summary>Optional Home Assistant script name invoked by the Deck "Bedtime" tile (e.g. "house_all_off").</summary>
    public string DeckBedtimeScript { get; init; } = "";

    /// <summary>Optional Home Assistant script name invoked by the Deck "All On" tile (e.g. "house_all_on").</summary>
    public string DeckAllLightsOnScript { get; init; } = "";

    /// <summary>Optional Home Assistant input_boolean or scene entity invoked by the Deck "Ambient" tile.</summary>
    public string DeckSceneToggleEntity { get; init; } = "";

    /// <summary>Optional local bridge endpoint returning unified T3 Code sessions JSON (empty keeps the Coming Up card).</summary>
    public string T3SessionsUrl { get; init; } = "";

    /// <summary>Optional bridge endpoint for opening clicked T3 sessions on a remote machine (e.g. Mac).</summary>
    public string T3OpenUrl { get; init; } = "";

    /// <summary>Optional renderer hook endpoint to lock the T3 sidebar to the clicked project.</summary>
    public string T3SidebarNavigateUrl { get; init; } = "";

    /// <summary>Fallback T3 environment ID used in t3code:// deep links when a session item omits envId.</summary>
    public string T3DefaultEnvId { get; init; } = "";

    /// <summary>Optional local Teleprompter HTTP server base URL (e.g. "http://127.0.0.1:16085") serving /api/editions, /api/launch, and /api/widget/close.</summary>
    public string TeleprompterBaseUrl { get; init; } = "";

    /// <summary>Optional list of LightTargets labels tinted to recording blue when Recording Mode turns on.</summary>
    public IReadOnlyList<string> RecordLightZones { get; init; } = [];

    /// <summary>Optional Home Assistant input_boolean entity turned off before applying Recording Mode lighting.</summary>
    public string RecordSceneOffEntity { get; init; } = "";

    /// <summary>Optional external executable invoked when Recording Mode toggles quiet-room mode (e.g. smart AC quiet script).</summary>
    public string RecordHookExecutable { get; init; } = "";

    /// <summary>Arguments passed to <see cref="RecordHookExecutable"/> when enabling Recording Mode with Quiet active.</summary>
    public string RecordHookQuietArgs { get; init; } = "";

    /// <summary>Arguments passed to <see cref="RecordHookExecutable"/> when exiting Recording Mode to restore previous state.</summary>
    public string RecordHookRestoreArgs { get; init; } = "";
}