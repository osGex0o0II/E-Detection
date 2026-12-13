using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public readonly record struct RunSetupReadinessState(
    bool IsRunning,
    bool IsDetectionConfigDirty,
    bool HasActiveConfig,
    string StatusText,
    string ReportPath,
    bool IsLocalInputReady,
    bool IsConfigReady);

public static class RunSetupReadinessPolicy
{
    public static bool ShouldShow(RunSetupReadinessState state) =>
        state.IsRunning
        || state.IsDetectionConfigDirty
        || !state.HasActiveConfig
        || RunStatusText.IsFailure(state.StatusText)
        || state.StatusText == RunStatusText.Completed
        || !string.IsNullOrWhiteSpace(state.ReportPath)
        || !state.IsLocalInputReady;

    public static string ResolveText(RunSetupReadinessState state)
    {
        if (state.IsRunning)
        {
            return "正在检测";
        }

        if (state.IsDetectionConfigDirty)
        {
            return "检测设置将自动保存";
        }

        if (!state.HasActiveConfig)
        {
            return "需要确认检测设置";
        }

        if (state.StatusText == RunStatusText.Blocked)
        {
            return "需要处理后再开始";
        }

        if (state.StatusText == RunStatusText.Failed)
        {
            return "检测未完成";
        }

        // WriteReport=false completes without a report path.  Checking the
        // report first here left that run showing "准备开始检测" instead of
        // "检测完成".
        if (state.StatusText == RunStatusText.Completed)
        {
            return RunStatusText.Completed;
        }

        if (!string.IsNullOrWhiteSpace(state.ReportPath))
        {
            return RunStatusText.Completed;
        }

        if (!state.IsLocalInputReady)
        {
            return "请选择输入目录";
        }

        return state.IsConfigReady ? "准备开始检测" : "确认检测设置";
    }
}
