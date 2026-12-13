using System.Runtime.InteropServices;
using EDetection.Desktop.Models;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation.Metadata;
using Windows.UI.ViewManagement;

namespace EDetection.Desktop.Views.Settings;

public sealed partial class PushChannelsSettingsSection : UserControl
{
    private const double StackedSummaryWidth = 460;

    private readonly UISettings _uiSettings = new();
    private bool _textScaleEventSubscribed;
    private bool? _stackedSummary;

    public PushChannelsSettingsSection()
    {
        InitializeComponent();
        SubscribeTextScaleChanges();
        Loaded += PushChannelsSettingsSection_Loaded;
        Unloaded += PushChannelsSettingsSection_Unloaded;
        SizeChanged += PushChannelsSettingsSection_SizeChanged;
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    public void SetCompactHeight(bool compact)
    {
        PushChannelsSectionRoot.Spacing = compact ? 6 : 8;
    }

    private void PushChannelsSettingsSection_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyResponsiveLayout();
    }

    private void PushChannelsSettingsSection_Unloaded(object sender, RoutedEventArgs e)
    {
        if (!_textScaleEventSubscribed)
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged -= UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = false;
    }

    private void PushChannelsSettingsSection_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyResponsiveLayout();

    private void SubscribeTextScaleChanges()
    {
        if (!ApiInformation.IsEventPresent(
                "Windows.UI.ViewManagement.UISettings",
                "TextScaleFactorChanged"))
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged += UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = true;
    }

    private void UiSettings_TextScaleFactorChanged(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(ApplyResponsiveLayout);

    private double GetTextScaleFactor() => Math.Max(1, _uiSettings.TextScaleFactor);

    private void ApplyResponsiveLayout()
    {
        var width = ActualWidth;
        if (width <= 0)
        {
            return;
        }

        var stacked = width / GetTextScaleFactor() < StackedSummaryWidth;
        if (_stackedSummary == stacked)
        {
            return;
        }

        _stackedSummary = stacked;
        foreach (var grid in FindDescendants<Grid>(PushChannelList))
        {
            if (string.Equals(grid.Name, "PushChannelSummaryGrid", StringComparison.Ordinal))
            {
                ApplySummaryGridLayout(grid, stacked);
            }
        }
    }

    private void PushChannelSummaryGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Grid grid)
        {
            ApplySummaryGridLayout(grid, _stackedSummary == true);
        }
    }

    private static void ApplySummaryGridLayout(Grid grid, bool stacked)
    {
        if (grid.ColumnDefinitions.Count < 2 || grid.RowDefinitions.Count < 2)
        {
            return;
        }

        grid.ColumnSpacing = stacked ? 0 : 8;
        grid.RowSpacing = stacked ? 6 : 0;
        grid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        grid.ColumnDefinitions[1].Width = stacked
            ? new GridLength(0)
            : GridLength.Auto;
        grid.RowDefinitions[1].Height = stacked
            ? GridLength.Auto
            : new GridLength(0);

        var actions = FindChildByName<FrameworkElement>(grid, "PushChannelActionsPanel");
        if (actions is null)
        {
            return;
        }

        Grid.SetRow(actions, stacked ? 1 : 0);
        Grid.SetColumn(actions, stacked ? 0 : 1);
        Grid.SetColumnSpan(actions, stacked ? 2 : 1);
        actions.HorizontalAlignment = stacked
            ? HorizontalAlignment.Left
            : HorizontalAlignment.Right;
    }

    private static T? FindChildByName<T>(DependencyObject root, string name)
        where T : FrameworkElement
    {
        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match && string.Equals(match.Name, name, StringComparison.Ordinal))
            {
                return match;
            }

            var nested = FindChildByName<T>(child, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindDescendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    private void AddNtfyChannel_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.AddPushChannel(PushChannelProviders.Ntfy);

    private void AddBarkChannel_Click(object sender, RoutedEventArgs e) =>
        ViewModel?.AddPushChannel(PushChannelProviders.Bark);

    private void ToggleEditor_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            item.IsExpanded = !item.IsExpanded;
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            ViewModel?.MovePushChannel(item, -1);
        }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            ViewModel?.MovePushChannel(item, 1);
        }
    }

    private async void DeleteChannel_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is not { } item || ViewModel is not { } viewModel)
        {
            return;
        }

        try
        {
            if (await ConfirmationDialog.ConfirmDestructiveActionAsync(
                    XamlRoot,
                    this,
                    "删除推送渠道？",
                    $"将删除“{item.DisplayName}”，并从本应用存储中清除其密钥。",
                    "删除渠道"))
            {
                viewModel.RemovePushChannel(item);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            viewModel.AddRuntimeLog("消息推送", "无法显示删除推送渠道确认对话框。");
        }
    }

    private void SaveSecret_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            ViewModel?.SavePushChannelSecret(item);
        }
    }

    private void ClearSecret_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is { } item)
        {
            ViewModel?.ClearPushChannelSecret(item);
        }
    }

    private async void SendTest_Click(object sender, RoutedEventArgs e)
    {
        if (GetItem(sender) is not { } item || ViewModel is not { } viewModel)
        {
            return;
        }

        if (item.TryGetAdvancedValidationError(out var fieldName, out var message))
        {
            // The advanced values are the only inputs hidden by the expander.
            // Open and focus the offending field before reporting the error so
            // the user does not hunt through a collapsed section.
            item.IsAdvancedExpanded = true;
            item.TestStatus.Fail(message);
            DispatcherQueue.TryEnqueue(() =>
            {
                DispatcherQueue.TryEnqueue(() => FocusAdvancedField(item, fieldName));
            });
            return;
        }

        await viewModel.SendTestPushChannelAsync(item);
    }

    private void FocusAdvancedField(PushChannelItemViewModel item, string fieldName)
    {
        var row = FindDescendants<Border>(PushChannelList).FirstOrDefault(border =>
            string.Equals(
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(border),
                item.RowAutomationId,
                StringComparison.Ordinal));
        if (row is null)
        {
            return;
        }

        foreach (var control in FindDescendants<Control>(row))
        {
            if (string.Equals(
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(control),
                    fieldName,
                    StringComparison.Ordinal)
                && control.Focus(FocusState.Programmatic))
            {
                return;
            }
        }
    }

    private static PushChannelItemViewModel? GetItem(object sender) =>
        (sender as FrameworkElement)?.DataContext as PushChannelItemViewModel;
}
