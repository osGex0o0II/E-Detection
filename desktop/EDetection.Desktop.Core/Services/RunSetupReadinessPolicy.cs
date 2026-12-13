namespace EDetection.Desktop.Services;

public readonly record struct RunSetupReadinessState(
    bool IsDetectionConfigDirty,
    bool HasActiveConfig,
    bool IsLocalInputReady,
    bool IsConfigReady);

/// <summary>
/// The left run-setup pane only explains something the operator must do before
/// starting.  Run states (preparing/running/completed/failed/cancelled) belong
/// to the top status band; repeating them here made one state appear twice.
/// </summary>
public static class RunSetupReadinessPolicy
{
    public static bool ShouldShow(RunSetupReadinessState state) =>
        state.IsDetectionConfigDirty
        || !state.HasActiveConfig
        || !state.IsLocalInputReady
        || !state.IsConfigReady;

    public static string ResolveText(RunSetupReadinessState state)
    {
        if (state.IsDetectionConfigDirty)
        {
            return "检测设置将自动保存";
        }

        if (!state.HasActiveConfig)
        {
            return "需要确认检测设置";
        }

        if (!state.IsLocalInputReady)
        {
            return "请选择输入目录";
        }

        return state.IsConfigReady ? "准备开始检测" : "确认检测设置";
    }
}
