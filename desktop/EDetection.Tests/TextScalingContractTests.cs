using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class TextScalingContractTests
{
    [Fact]
    public void InlineStatusRowGrowsAndWrapsInsteadOfUsingAFixedTwentyDipHeight()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Controls/InlineStatusRow.xaml");

        Assert.DoesNotMatch("(?<!Min)Height=\"20\"", xaml);
        Assert.Contains("MinHeight=\"20\"", xaml);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", xaml);
        Assert.DoesNotContain("TextWrapping=\"NoWrap\"", xaml);
        Assert.DoesNotContain("TextTrimming=\"CharacterEllipsis\"", xaml);
    }

    [Fact]
    public void IconButtonsKeepTheirThirtyTwoDipHitArea()
    {
        var styles = ReadSource("desktop/EDetection.Desktop/Styles/Common.xaml");
        var button = Regex.Match(
            styles,
            @"<Style x:Key=""UtilityIconButtonStyle""[\s\S]*?</Style>").Value;

        Assert.NotEmpty(button);
        Assert.Contains("<Setter Property=\"Width\" Value=\"32\" />", button);
        Assert.Contains("<Setter Property=\"Height\" Value=\"32\" />", button);
    }

    [Fact]
    public void DetailColumnsUseAutoWithMinimumWidthsAndTheActionRowStacks()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        Assert.Contains("x:Name=\"DetailHeaderSeverityColumn\" Width=\"Auto\" MinWidth=\"56\"", xaml);
        Assert.Contains("x:Name=\"DetailHeaderValueColumn\" Width=\"Auto\" MinWidth=\"72\"", xaml);
        Assert.Contains("x:Name=\"DetailIssueColumn\" Width=\"Auto\" MinWidth=\"120\"", xaml);
        Assert.Contains("<ColumnDefinition Width=\"Auto\" MinWidth=\"56\" />", xaml);
        Assert.Contains("<ColumnDefinition Width=\"Auto\" MinWidth=\"72\" />", xaml);
        Assert.Contains("<ColumnDefinition Width=\"Auto\" MinWidth=\"76\" />", xaml);
        Assert.Contains("<ColumnDefinition Width=\"Auto\" MinWidth=\"72\" />", xaml);
        Assert.Contains("DetailActionsPanel.Orientation = stackActions", behind);
        Assert.Contains("var stackButtons = effectiveWidth < 520", behind);
        Assert.Contains("ApplyDetailFilterLayout(effectiveWidth < WideFilterWidth, stackButtons)", behind);
        Assert.Contains("GetTextScaleFactor", behind);
        Assert.Contains("ReportActionsPanel.Orientation = stackButtons", behind);
    }

    [Fact]
    public void LongButtonLabelsUseWrappingGridsInsteadOfHorizontalStacks()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        foreach (var xaml in new[] { settings, runSetup, workbench })
        {
            Assert.Contains("TextWrapping=\"WrapWholeWords\"", xaml);
        }

        Assert.Contains("HorizontalContentAlignment=\"Stretch\"", settings);
        Assert.Contains("HorizontalContentAlignment=\"Stretch\"", runSetup);
        Assert.Contains("HorizontalContentAlignment=\"Stretch\"", workbench);
    }

    [Fact]
    public void ReportFilterAndStatusColumnsAreContentSizedWithMinimums()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml.cs");

        Assert.Contains("x:Name=\"ReportFilterColumn\" Width=\"Auto\" MinWidth=\"118\"", runSetup);
        Assert.Contains("MinWidth=\"64\"", runSetup);
        Assert.Contains("MaxWidth=\"120\"", runSetup);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", runSetup);
        Assert.Contains("ReportFilterColumn.Width = compact ? new GridLength(0) : GridLength.Auto;", behind);
        Assert.Contains("e.NewSize.Width / GetTextScaleFactor() < CompactSetupPaneWidth", behind);
    }

    [Fact]
    public void NoHorizontalScrollIsEnabledForDenseLists()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        Assert.Contains("ScrollViewer.HorizontalScrollBarVisibility=\"Disabled\"", runSetup);
        Assert.Contains("ScrollViewer.HorizontalScrollBarVisibility=\"Disabled\"", workbench);
        Assert.Contains("ScrollViewer.HorizontalScrollMode=\"Disabled\"", runSetup);
        Assert.Contains("ScrollViewer.HorizontalScrollMode=\"Disabled\"", workbench);
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
