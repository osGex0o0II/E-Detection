using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class PendingTextCommitContractTests
{
    [Fact]
    public void CommitHelperUpdatesVisibleTextBoxAndPasswordBoxBindings()
    {
        var committer = ReadSource("desktop/EDetection.Desktop/Infrastructure/TextEditCommitter.cs");

        Assert.Contains("TextBox.TextProperty", committer);
        Assert.Contains("PasswordBox.PasswordProperty", committer);
        Assert.Contains("UpdateSource()", committer);
        Assert.Contains("IsEffectivelyVisible", committer);
        Assert.Contains("HasNumberBoxAncestor", committer);
        Assert.Contains("IsLoaded: true", committer);
    }

    [Fact]
    public void BothPageSurfacesExposeTheTextCommitBoundary()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml.cs");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");

        Assert.Contains("public bool CommitPendingTextEdits()", settings);
        Assert.Contains("TextEditCommitter.CommitPendingEdits(SettingsRoot)", settings);
        Assert.Contains("public bool CommitPendingTextEdits()", runSetup);
        Assert.Contains("TextEditCommitter.CommitPendingEdits(RunSetupRoot)", runSetup);
        Assert.Contains("public bool CommitPendingTextEdits()", shell);
        Assert.Contains("RunSetup.CommitPendingTextEdits() | ShellSettings.CommitPendingTextEdits()", shell);
        Assert.Contains("public void CommitPendingEdits()", shell);
        Assert.Contains("CommitPendingTextEdits();", shell);
        Assert.Contains("CommitPendingDetectionEdits();", shell);
    }

    [Fact]
    public void PageSwitchesAndSettingsCategorySwitchesFlushTextFirst()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var settingsPage = MethodBody(shell, "ShowSettingsPage");
        var workbenchPage = MethodBody(shell, "ShowWorkbench");

        Assert.Contains("RunSetup.CommitPendingTextEdits();", settingsPage);
        Assert.Contains("CommitPendingEdits();", workbenchPage);
        Assert.Equal(2, Regex.Matches(navigation, "CommitPendingTextEdits\\(\\);").Count);
        Assert.True(
            navigation.IndexOf("CommitPendingTextEdits();", StringComparison.Ordinal)
            < navigation.IndexOf("CommitPendingDetectionEdits();", StringComparison.Ordinal),
            "Text must be committed before category content is swapped.");
    }

    [Fact]
    public void StartImportAndExportRequestACommitBeforeReadingTheViewModel()
    {
        var runCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunCommands.cs");
        var settingsCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var actions = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");

        var start = MethodBody(runCommands, "StartAsync");
        Assert.True(
            start.IndexOf("CommitPendingEditsRequested?.Invoke", StringComparison.Ordinal)
            < start.IndexOf("FlushDetectionConfig()", StringComparison.Ordinal),
            "Start must flush visible text before the detector config is read.");

        Assert.Equal(2, Regex.Matches(settingsCommands, "CommitPendingEditsRequested\\?\\.Invoke").Count);
        Assert.Equal(2, Regex.Matches(actions, "CommitPendingTextEdits\\(\\);").Count);
        Assert.Contains("ViewModel_CommitPendingEditsRequested", shell);
        Assert.Contains("newViewModel.CommitPendingEditsRequested +=", shell);
        Assert.Contains("_observedViewModel.CommitPendingEditsRequested -=", shell);
    }

    [Fact]
    public void LostFocusBindingsStayCoveredByTheBoundaryCommit()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var push = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");

        Assert.Contains(
            "Text=\"{Binding InputDirectory, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"",
            runSetup);
        Assert.Contains(
            "Text=\"{Binding OutputDirectory, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"",
            runSetup);
        Assert.Contains(
            "Text=\"{Binding LlmEndpoint, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"",
            settings);
        Assert.Contains(
            "Text=\"{Binding LlmModel, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"",
            settings);
        Assert.Contains(
            "Password=\"{Binding PendingLlmApiKey, Mode=TwoWay}\"",
            settings);
        Assert.Equal(4, Regex.Matches(push, "UpdateSourceTrigger=LostFocus").Count);
        Assert.Contains("Password=\"{Binding PendingSecret, Mode=TwoWay}\"", push);
    }

    private static string MethodBody(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            $@"(?:private|public|internal|protected)\s+(?:static\s+)?(?:async\s+)?(?:bool|void|Task|string)[^(]*\b{methodName}\b[\s\S]*?\n    }}\n",
            RegexOptions.Singleline);
        Assert.True(match.Success, $"{methodName} was not found.");
        return match.Value;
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
