using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class DetectionWorkbenchView
{
    private bool _showingEvidence;

    internal void ShowDetails()
    {
        WorkbenchTabs.SelectedIndex = 0;
        DetailTable.Focus(FocusState.Programmatic);
        DetailCard.StartBringIntoView(new BringIntoViewOptions
        {
            VerticalAlignmentRatio = 0,
            AnimationDesired = _motionSettings.AnimationsEnabled,
        });
    }

    private async void DetailTable_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_showingEvidence || e.ClickedItem is not DetailRangeGroup group || XamlRoot is null) return;
        _showingEvidence = true;
        try
        {
            var text = new TextBlock
            {
                Text = DetailEvidence.Format(group),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            };
            AutomationProperties.SetAutomationId(text, "EvidenceText");
            var body = new StackPanel { Spacing = 12, Width = Math.Clamp(XamlRoot.Size.Width - 110, 220, 456) };
            var days = group.Details.Select(d => d.PhaseDay).Distinct().Take(2).ToArray();
            if (days.Length == 1 && days[0] is { } day)
            {
                body.Children.Add(new TextBlock { Text = $"{group.Device} · {group.DateText}", TextWrapping = TextWrapping.Wrap });
                AddPhaseChart(body, day, true);
                AddPhaseChart(body, day, false);
                if (day.HasRejectedTimes)
                    body.Children.Add(new TextBlock { Text = "已排除重复整点或无法识别为整点的记录。", TextWrapping = TextWrapping.Wrap });
                var readings = new Expander
                {
                    Header = "逐时读数（24 小时）",
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Content = new TextBlock
                    {
                        Text = DetailEvidence.FormatHourlyReadings(day),
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                    },
                };
                AutomationProperties.SetAutomationId(readings, "HourlyReadings");
                body.Children.Add(readings);
            }
            body.Children.Add(text);
            var dialog = new ContentDialog
            {
                Title = "判定依据",
                CloseButtonText = "关闭",
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Content = new ScrollViewer
                {
                    Content = body,
                    MaxHeight = Math.Clamp(XamlRoot.Size.Height - 200, 140, 480),
                    HorizontalScrollMode = ScrollMode.Disabled,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                },
            };
            await dialog.ShowAsync();
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            StartupDiagnostics.WriteException("Detail evidence dialog unavailable", ex);
        }
        finally { _showingEvidence = false; }
    }
}
