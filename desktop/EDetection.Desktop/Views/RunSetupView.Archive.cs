using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class RunSetupView
{
    private bool _archiving;

    private void Header_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var stack = e.NewSize.Width / GetTextScaleFactor() < 238;
        Grid.SetRow(WriteReportToggle, stack ? 1 : 0);
        Grid.SetColumn(WriteReportToggle, stack ? 0 : 1);
        WriteReportToggle.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    private async Task<bool> ChooseArchiveAsync()
    {
        var folder = await PickFolderAsync();
        if (folder == null) return false;
        ArchivePath.Text = folder.Path;
        return true;
    }

    private async void ChooseArchive_Click(object sender, RoutedEventArgs e)
    {
        try { await ChooseArchiveAsync(); }
        catch (Exception ex) { PickerFailureFeedback.Report(ViewModel, "无法选择归档目录", ex); }
    }

    private async void Archive_Click(object sender, RoutedEventArgs e)
    {
        if (_archiving || ViewModel is not { CanEditRunConfiguration: true } vm) return;
        _archiving = true;
        var button = (Button)sender;
        button.Content = "正在核对…";
        try
        {
            CommitPendingTextEdits();
            var input = vm.InputDirectory;
            if (!Directory.Exists(input))
            {
                await ArchiveDialog("归档数据", "请先选择包含待归档 CSV 的输入目录。").ShowAsync();
                return;
            }
            if (string.IsNullOrWhiteSpace(ArchivePath.Text) && !await ChooseArchiveAsync()) return;
            var root = ArchivePath.Text.Trim();
            if (!Directory.Exists(root))
            {
                await ArchiveDialog("归档目录不可用", "请选择已存在且可访问的文件夹。首次归档可以选择空文件夹。").ShowAsync();
                return;
            }
            var plan = await Task.Run(() => ReportArchive.Preview(input, root));
            var count = plan.Files.Count(f => f.Destination != null);
            var folders = plan.Files.Where(f => f.Destination != null)
                .Select(f => Path.GetDirectoryName(f.Destination!)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var message = plan.Files.Count == 0 ? "没有待归档的 CSV。同一目录只整理根目录散放的文件。" :
                count == 0 ? plan.Initialize
                    ? "未找到带日期的运行日报，未创建文件夹。请核对文件名，例如「设备运行日报_20261218.csv」。"
                    : "没有可安全移动的文件。请核对同名文件，或在对应子目录放入一份同设备的历史日报后重试。" :
                (plan.Initialize ? $"首次归档，将按日报名称新建 {folders} 个文件夹。" : "按已有日报匹配目录。") +
                $"移动 {count} 份，保留 {plan.Files.Count - count} 份。原位置不留副本，不覆盖文件。";
            var lines = plan.Files.Select(f => Path.GetRelativePath(plan.Input, f.Source) + " → " +
                (f.Destination == null ? "保留 · " + f.Reason : Path.GetRelativePath(plan.Root, f.Destination)));
            var preview = ArchiveDialog("归档预览", $"{message}\n\n来源  {plan.Input}\n归档  {plan.Root}\n\n" +
                string.Join("\n", lines));
            if (count > 0)
            {
                preview.CloseButtonText = "取消";
                preview.DefaultButton = ContentDialogButton.Close;
                preview.PrimaryButtonText = plan.Initialize ? "新建目录并移动" : "确认移动";
            }
            if (await preview.ShowAsync() != ContentDialogResult.Primary) return;
            if (!vm.CanEditRunConfiguration || vm.InputDirectory != input || root != ArchivePath.Text.Trim())
            {
                await ArchiveDialog("未移动文件", "目录或检测状态已变化，请重新预览。").ShowAsync();
                return;
            }
            button.Content = "正在归档…";
            var progress = ArchiveDialog("正在归档", "正在重新核对文件和目标目录…");
            progress.CloseButtonText = "";
            var running = true;
            progress.Closing += (_, args) => args.Cancel = running;
            var shown = progress.ShowAsync();
            IReadOnlyList<ReportArchive.Entry> results;
            try { results = await Task.Run(() => ReportArchive.Move(plan)); }
            finally
            {
                running = false;
                progress.Hide();
                await shown;
            }
            var moved = results.Count(f => f.Reason.Length == 0);
            var kept = results.Where(f => f.Reason.Length > 0)
                .Select(f => $"{Path.GetRelativePath(plan.Input, f.Source)} · {f.Reason}");
            await ArchiveDialog("归档结果", $"已移动 {moved} 份，保留 {results.Count - moved} 份。\n\n" +
                string.Join("\n", kept)).ShowAsync();
        }
        catch (Exception ex)
        {
            PickerFailureFeedback.Report(ViewModel, "归档未完成，请核对目录、权限和文件状态", ex);
        }
        finally
        {
            _archiving = false;
            button.Content = "归档数据";
        }
    }

    private ContentDialog ArchiveDialog(string title, string message) => new()
    {
        Title = title,
        XamlRoot = XamlRoot,
        RequestedTheme = ActualTheme,
        CloseButtonText = "关闭",
        Content = new ScrollViewer
        {
            MaxHeight = 320,
            Content = new TextBlock { Margin = new Thickness(0, 0, 18, 0), Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
        }
    };
}
