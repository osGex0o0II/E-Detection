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
            var dialog = new ContentDialog
            {
                Title = "判定依据",
                CloseButtonText = "关闭",
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Content = new ScrollViewer
                {
                    Content = text,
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
