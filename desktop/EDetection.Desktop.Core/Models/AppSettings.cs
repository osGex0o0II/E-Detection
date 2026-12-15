using System.Text.Json.Serialization;

namespace EDetection.Desktop.Models;

public sealed class AppSettings
{
    public int SettingsVersion { get; set; }

    public string InputDirectory { get; set; } = "";

    public string OutputDirectory { get; set; } = "";

    public string ConfigPath { get; set; } = "";

    public bool WriteReport { get; set; } = true;

    public string ReportFileNameTemplate { get; set; } =
        EDetection.NativeCore.Services.ReportFileNamePolicy.DefaultTemplate;

    public bool CloseToTrayOnClose { get; set; }

    public bool StartMinimizedToTray { get; set; }

    public bool AutoStartOnSignIn { get; set; }

    public bool EnableDesktopNotifications { get; set; } = true;

    public bool EnableLlmAssistant { get; set; }

    public string LlmEndpoint { get; set; } = "";

    public string LlmModel { get; set; } = "";

    public bool EnableNtfyNotifications { get; set; }

    public string NtfyServerUrl { get; set; } = "https://ntfy.sh";

    public string NtfyTopic { get; set; } = "";

    public int SelectedNtfyPriorityIndex { get; set; } = 2;

    public bool EnableBarkNotifications { get; set; }

    public string BarkServerUrl { get; set; } = "https://api.day.app";

    public string BarkGroup { get; set; } = "E-Detection";

    // Multi-channel push.  SettingsVersion stays at 10; when PushChannels is
    // absent the loader migrates the legacy ntfy/Bark members above, and an
    // explicit empty list means the user removed every channel.
    [JsonConverter(typeof(TolerantPushPolicyConverter))]
    public string PushPolicy { get; set; } = PushChannelPolicy.All;

    [JsonConverter(typeof(TolerantPushChannelListConverter))]
    public List<PushChannelSettings>? PushChannels { get; set; }

    public int SelectedLogRetentionIndex { get; set; } = 1;

    public int SelectedRecentReportLimitIndex { get; set; } = 1;

    public List<RecentReport> RecentReports { get; set; } = [];

    public int SelectedThemeIndex { get; set; } = 0;

    // SelectedBackdropIndex is the pre-2.0.5 compatibility field.  New saves
    // dual-write it (Mica/Mica Alt -> 0, Acrylic -> 1) while the material name
    // is the authoritative value.
    public int SelectedBackdropIndex { get; set; } = 0;

    public string SelectedBackdropMaterial { get; set; } = "Mica";

    public bool EnablePoetryStatus { get; set; }

    public string PoetryServiceUrl { get; set; } = "https://poetry.palemoky.com/";

    public int SelectedPoetryLanguageIndex { get; set; }

    // Empty = random.  Non-empty values are exact genre names from the
    // service's /api/types response.  Missing in older settings files, so the
    // property default keeps them compatible without changing SettingsVersion.
    public string SelectedPoetryGenre { get; set; } = "";

    public int WindowLeft { get; set; } = -1;

    public int WindowTop { get; set; } = -1;

    public int WindowWidth { get; set; }

    public int WindowHeight { get; set; }

    public bool IsWindowMaximized { get; set; }

    // 2 = physical position + DIP size + saved display DPI (current), 1 =
    // legacy DIP, 0 = legacy physical pixels.  Missing in older files, so the
    // default keeps their saved placement readable without changing
    // SettingsVersion.
    public int WindowPlacementVersion { get; set; }

    // Effective DPI of the display the version 2 placement was saved on
    // (96 = 100%).  0 = not recorded (legacy files or a failed probe).
    public int WindowPlacementDpi { get; set; }

    public bool AutomaticUpdateChecksEnabled { get; set; } = true;

    public int SelectedUpdateCheckIntervalIndex { get; set; }

    public DateTimeOffset? LastUpdateCheckUtc { get; set; }

    public string LastUpdateCheckVersion { get; set; } = "";

    public string LastNotifiedUpdateVersion { get; set; } = "";

    public DateTimeOffset? LastNotifiedUpdateUtc { get; set; }
}
