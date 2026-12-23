using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private async void BrowseArchive_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            if (App.CurrentWindow is null || ViewModel is not { } vm) return;
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentWindow));
            if (await picker.PickSingleFolderAsync() is { } folder && vm.CanEditRunConfiguration)
                vm.ArchiveDirectory = folder.Path;
        }
        catch (Exception ex) { MigrationStatus.Text = $"选择目录失败：{ex.Message}"; }
    }

    private async void MigrateProfiles_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel is not { CanEditRunConfiguration: true } vm) return;
        if (_profileDirty) { MigrationStatus.Text = "请先保存或还原设备档案。"; return; }
        var input = vm.InputDirectory;
        var destination = vm.ArchiveDirectory.Trim();
        var button = (Microsoft.UI.Xaml.Controls.Button)sender;
        button.IsEnabled = false;
        try
        {
            MigrationStatus.Text = "正在核对档案…";
            var plan = await Task.Run(() => ProfileMigration.Preview(input, destination));
            var count = plan.Changes.Count(x => x.Reason.Length == 0);
            var lines = plan.Changes.Select(x => $"{x.Source} → {x.Target}  {x.Reason}");
            var preview = $"将复制 {count} 份，跳过 {plan.Changes.Length - count} 份。\n{destination}\n" +
                string.Join("\n", lines);
            MigrationStatus.Text = plan.Changes.Length == 0 ? "来源目录尚未保存档案。" : preview;
            if (count == 0 || !await ConfirmActionAsync("确认复制设备档案？", preview, "复制档案")) return;
            if (input != vm.InputDirectory || destination != vm.ArchiveDirectory.Trim() || !vm.CanEditRunConfiguration || _profileDirty)
                throw new InvalidOperationException("检测状态或目录已变化，请重新预览。");
            var copied = await Task.Run(() => ProfileMigration.Apply(plan));
            MigrationStatus.Text = $"已复制 {copied} 份档案。将工作台输入目录切换到归档目录即可查看。";
        }
        catch (Exception ex) { MigrationStatus.Text = $"未完成迁移：{ex.Message}"; }
        finally { button.IsEnabled = true; }
    }
}
