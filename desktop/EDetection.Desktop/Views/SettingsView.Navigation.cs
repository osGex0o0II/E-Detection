using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    public void NavigateToSectionByName(string sectionName)
    {
        SelectCategoryBySection(sectionName);
        NavigateToElementByName(sectionName);
    }

    private void SettingsNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs e)
    {
        if (_suppressCategoryScroll)
        {
            return;
        }

        if (sender.SelectedItem is not NavigationViewItem { Tag: string sectionName }
            || SettingsScroll is null)
        {
            return;
        }

        // Switching categories is a save boundary.  A failed validation keeps
        // the dirty state and must keep its feedback visible after the swap.
        CommitPendingTextEdits();
        CommitPendingDetectionEdits();
        var flushed = ViewModel?.FlushDetectionConfig() ?? true;
        ShowCategory(sectionName);
        if (!flushed)
        {
            ViewModel?.ReopenSettingsFeedback();
        }
    }

    private void SelectCategoryBySection(string sectionName)
    {
        // Search navigation and restored-category selection bypass
        // SelectionChanged, so they are save boundaries too.
        CommitPendingTextEdits();
        CommitPendingDetectionEdits();
        var flushed = ViewModel?.FlushDetectionConfig() ?? true;
        var categorySectionName = GetCategorySectionName(sectionName);
        foreach (var item in EnumerateNavigationItems())
        {
            if (item.Tag is string itemSection
                && string.Equals(itemSection, categorySectionName, StringComparison.Ordinal))
            {
                _suppressCategoryScroll = true;
                SettingsNavigation.SelectedItem = item;
                _suppressCategoryScroll = false;
                ShowCategory(categorySectionName);
                if (!flushed)
                {
                    ViewModel?.ReopenSettingsFeedback();
                }

                return;
            }
        }
    }

    private IEnumerable<NavigationViewItem> EnumerateNavigationItems() =>
        SettingsNavigation.MenuItems
            .OfType<NavigationViewItem>()
            .Concat(SettingsNavigation.FooterMenuItems.OfType<NavigationViewItem>());

    private void ShowCategory(string categorySectionName)
    {
        var categoryChanged = !string.Equals(
            _lastCategorySectionName,
            categorySectionName,
            StringComparison.Ordinal);
        _lastCategorySectionName = categorySectionName;

        // Feedback belongs to the category where the action ran; leaving it
        // open while navigating makes the new category look like it failed.
        SettingsFeedbackBar.IsOpen = false;

        var panel = GetCategoryPanel(categorySectionName);
        if (!ReferenceEquals(SettingsCategoryHost.Content, panel))
        {
            // The platform transition is fixed-duration and cannot be styled.
            // Remove it entirely when the user prefers reduced motion so the
            // swap is immediate and never flashes a fade.
            SettingsCategoryHost.ContentTransitions = categoryChanged
                && _motionSettings.AnimationsEnabled
                ? _categoryTransitions
                : null;

            // A panel lives either in the collapsed cache or in the host, never
            // in both.  Sections inside it are the same instances in either
            // place, so expander state, automation peers and search targets
            // survive the re-parenting.
            SettingsCategoryPanelCache.Children.Remove(panel);
            SettingsCategoryHost.Content = panel;
        }

        SettingsScroll.ChangeView(null, 0, null, disableAnimation: true);
        UpdateResponsiveLayout();
    }

    private void FocusSearchTarget(string elementName)
    {
        if (FindFocusTarget(elementName) is not DependencyObject root)
        {
            return;
        }

        // Descendants first, then the container itself.  A SettingsCard is a
        // ContentControl and therefore focusable, so focusing the root first
        // would park focus on the card shell instead of the editor inside it
        // (the pre-migration rows were plain Grids, which are not focusable,
        // so the BFS always reached the real control).
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (!ReferenceEquals(current, root) && current is Control control && TryFocus(control))
            {
                return;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < childCount; i++)
            {
                pending.Enqueue(VisualTreeHelper.GetChild(current, i));
            }
        }

        if (root is Control rootControl && TryFocus(rootControl))
        {
            return;
        }

        SettingsSearchBox.Focus(FocusState.Programmatic);
    }

    private DependencyObject? FindFocusTarget(string elementName)
    {
        // The merged About diagnostics card is a Border and its health
        // summary is an InfoBar; neither reliably accepts focus.  Send focus
        // to a real action in the same card while NavigateToElementByName
        // still scrolls the requested section into view.
        var focusName = elementName switch
        {
            "AboutHealthSummary" or "AboutDiagnosticsCard" => "AboutRefreshDiagnosticsButton",
            _ => elementName,
        };
        return FindSearchTarget(focusName) ?? FindSearchTarget(elementName);
    }

    private static bool TryFocus(Control control) =>
        control.IsEnabled
        && control.Visibility == Visibility.Visible
        && control.Focus(FocusState.Programmatic);

    private void NavigateToElementByName(string elementName)
    {
        if (FindSearchTarget(elementName) is not FrameworkElement element)
        {
            return;
        }

        element.StartBringIntoView(new BringIntoViewOptions
        {
            AnimationDesired = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled,
            VerticalAlignmentRatio = 0,
        });
    }

    /// <summary>
    /// Search targets can live in a nested UserControl (the About section), so
    /// <see cref="FrameworkElement.FindName"/> only sees the SettingsView
    /// namescope.  Fall back to the visual tree and match either x:Name or the
    /// automation id used by the nested control.
    /// </summary>
    private DependencyObject? FindSearchTarget(string elementName)
    {
        var target = FindSearchTargetCore(elementName);
        if (target is not null)
        {
            return target;
        }

        // The push-channel toolbar only exists once at least one channel is
        // present; the empty state has its own add button.  Search uses the
        // toolbar target for configured lists and falls back so a fresh profile
        // still lands on an actionable "添加推送渠道" button.
        return string.Equals(elementName, "AddPushChannelToolbarButton", StringComparison.Ordinal)
            ? FindSearchTargetCore("AddPushChannelButton")
            : null;
    }

    private DependencyObject? FindSearchTargetCore(string elementName)
    {
        if (FindName(elementName) is DependencyObject named)
        {
            return named;
        }

        foreach (var element in FindDescendants<FrameworkElement>(SettingsContentStack))
        {
            if (string.Equals(element.Name, elementName, StringComparison.Ordinal)
                || string.Equals(
                    AutomationProperties.GetAutomationId(element),
                    elementName,
                    StringComparison.Ordinal))
            {
                return element;
            }
        }

        return null;
    }

    private void ExpandSearchEntryContainers(SettingsSearchEntry entry)
    {
        if (entry.ExpandMoreThresholds)
        {
            MoreThresholdsExpander.IsExpanded = true;
        }

        if (!string.IsNullOrWhiteSpace(entry.ExpanderName)
            && FindName(entry.ExpanderName) is CommunityToolkit.WinUI.Controls.SettingsExpander expander)
        {
            expander.IsExpanded = true;
        }

        if (entry.ExpandAllForSearch && ViewModel is { } viewModel)
        {
            // Push-channel editors live inside a data template.  Search for a
            // channel-level field must open the row and its 高级设置 expander;
            // otherwise the focused control would still be collapsed.
            foreach (var channel in viewModel.PushChannels)
            {
                channel.IsExpanded = true;
                channel.IsAdvancedExpanded = true;
            }
        }

        // Some sections still use a plain Expander instead of the toolkit
        // SettingsExpander.  Search must open those containers so their
        // actions are reachable.  The merged About diagnostics card no longer
        // uses an expander and is always visible.
        if (!string.IsNullOrWhiteSpace(entry.ExpanderName)
            && FindSearchTarget(entry.ExpanderName) is Expander plainExpander)
        {
            plainExpander.IsExpanded = true;
        }

        UpdateResponsiveLayout();
    }

    private void SettingsScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout();
    }

    private void SettingsNavigation_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout();
    }

    private void SettingsView_Loaded(object sender, RoutedEventArgs e)
    {
        SelectCategoryBySection(_lastCategorySectionName);
        UpdateResponsiveLayout();
    }

    private void SettingsExpander_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        QueueResponsiveLayoutRefresh(sender);
    }

    /// <summary>
    /// Expanding an expander reveals grids whose columns are rebuilt by
    /// <see cref="UpdateResponsiveLayout"/>; the layout must be re-measured once
    /// the content has been measured, and once more after that pass has
    /// applied, hence the nested dispatch.</summary>
    private void QueueResponsiveLayoutRefresh(FrameworkElement sender)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateResponsiveLayout();
            DispatcherQueue.TryEnqueue(() =>
            {
                sender.UpdateLayout();
                UpdateResponsiveLayout();
            });
        });
    }

    private static string GetCategorySectionName(string sectionName) =>
        sectionName switch
        {
            "ThresholdsSection" or "DetectionRulesSection" => "DefaultsSection",
            "LogsSection" or "DataCleanupSection" => "ReportsSection",
            "AppearanceSection" => "WindowSection",
            "UpdatesSection" => "AboutSection",
            _ => sectionName,
        };

    private StackPanel GetCategoryPanel(string categorySectionName) =>
        categorySectionName switch
        {
            "ReportsSection" => ReportsCategoryPanel,
            "WindowSection" => GeneralCategoryPanel,
            "NotificationsSection" => NotificationsCategoryPanel,
            "LlmSection" => IntegrationsCategoryPanel,
            "UpdatesSection" or "AboutSection" => AboutCategoryPanel,
            _ => DetectionCategoryPanel,
        };
}
