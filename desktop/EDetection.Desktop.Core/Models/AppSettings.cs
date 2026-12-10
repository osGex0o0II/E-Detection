using System.Text.Json.Serialization;

namespace EDetection.Desktop.Models;

public sealed class AppSettings
{
    public int SettingsVersion { get; set; }

    public string InputDirectory { get; set; } = "";

    public string OutputDirectory { get; set; } = "";

    public string ConfigPath { get; set; } = "";

    public bool WriteReport { get; set; } = true;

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

    // Legacy flag from the era of two competing update controls.  It is read
    // only from the raw JSON during migration; new files must not persist it.
    [JsonIgnore]
    public bool EnableUpdateChecks { get; set; } = true;

    public int SelectedUpdateChannelIndex { get; set; }

    public string UpdateFeedUrl { get; set; } = "https://github.com/osGex0o0II/E-Detection/releases/latest";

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
}
