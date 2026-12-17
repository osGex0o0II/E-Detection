using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace EDetection.Build;

internal static partial class Program
{
    private static void InstallerTest()
    {
        const string windows = @"Software\Microsoft\Windows\CurrentVersion\";
        const string registration = windows + @"Uninstall\{0EAA42D9-6459-480D-9EB8-5FA69C9BADBB}_is1";
        const string paths = windows + @"App Paths\" + Entry;
        const string task = "EDetection Autostart";
        const string startup = "EDetection";
        var hive = Registry.CurrentUser;
        string? Value(string key, string name = "")
        {
            using var k = hive.OpenSubKey(key);
            return k?.GetValue(name)?.ToString();
        }

        Check(Env("GITHUB_ACTIONS") == "true" && Env("RUNNER_ENVIRONMENT") == "github-hosted", "Requires disposable hosted Windows runner");
        Check(Value(registration, "DisplayName") == null, "Existing uninstall registration");
        Check(Value(paths) == null, "Existing App Paths registration");
        Check(Value(windows + "Run", startup) == null, "Existing startup preference");
        Check(Process.GetProcessesByName("E-Detection").Length == 0, "Running application");
        Check(!File.Exists(Path.Combine(Env("LOCALAPPDATA"), @"Programs\EDetection", Entry)), "Existing executable");

        // Earlier regression tests may have initialized the default profile. The
        // installer must leave it untouched even when /RemoveSettings is used.
        var profile = Path.Combine(Env("LOCALAPPDATA"), @"E-Detection\Desktop");
        string[] Snapshot() => !Directory.Exists(profile) ? [] : Directory.EnumerateFiles(profile, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(file =>
            {
                using var stream = File.OpenRead(file);
                return file + ":" + Convert.ToHexString(SHA256.HashData(stream));
            }).ToArray();
        var baseline = Snapshot();
        Console.WriteLine($"Default profile files before isolated install: {baseline.Length}");
        Fresh(Smoke);
        var local = Directory.CreateDirectory(Path.Combine(Smoke, "localappdata")).FullName;
        var settings = Directory.CreateDirectory(Path.Combine(local, @"E-Detection\Desktop")).FullName;
        var app = Path.Combine(Smoke, "app");
        var exe = Path.Combine(app, Entry);
        var uninstaller = Path.Combine(app, "unins000.exe");
        var info = FileVersionInfo.GetVersionInfo(Setup);
        Check(info.ProductName?.Trim() == "E-Detection" && info.CompanyName?.Trim() == "E-Detection OSS" &&
            info.FileDescription?.Contains("安装程序") == true && !string.IsNullOrWhiteSpace(info.LegalCopyright) &&
            info.ProductVersion?.Trim() == Version, $"Setup metadata for {info.ProductName?.Trim()} {info.ProductVersion?.Trim()}, expected {Version}");

        int Execute(string tool, params string[] args)
        {
            var start = new ProcessStartInfo(tool);
            start.Environment["LOCALAPPDATA"] = local;
            start.Environment["EDETECTION_DESKTOP_SETTINGS_DIR"] = settings;
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var p = Process.Start(start)!;
            if (!p.WaitForExit(180000))
            {
                p.Kill(true);
                throw new TimeoutException(tool);
            }
            Console.WriteLine($"{Path.GetFileName(tool)} exit {p.ExitCode}");
            return p.ExitCode;
        }
        bool HasTask() => Execute("schtasks.exe", "/Query", "/TN", task) == 0;
        Check(!HasTask(), "Existing startup task");

        int Install(string folder, string name) => Execute(Setup, "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-",
            "/LANG=chinesesimplified", "/DIR=" + folder, "/LOG=" + Path.Combine(Smoke, name + ".log"));
        foreach (var name in new[] { "UnsafeRoot", "ordinary", "impostor" })
        {
            var dir = Path.Combine(Smoke, name);
            var marker = Path.Combine(Directory.CreateDirectory(name == "impostor" ? Path.Combine(dir, "Assets") : dir).FullName, "user.txt");
            if (name != "UnsafeRoot") File.WriteAllText(marker, "preserve");
            if (name == "impostor") File.WriteAllText(Path.Combine(dir, "install-manifest.json"), """{"Product":"not E-Detection"}""");
            Check(Install(dir, name) != 0 && !File.Exists(Path.Combine(dir, Entry)) &&
                (name == "UnsafeRoot" || File.ReadAllText(marker) == "preserve"), $"Unsafe install: {dir}");
        }

        void VerifyInstallation()
        {
            Health(app, true);
            Check(FileVersionInfo.GetVersionInfo(exe).FileVersion?.Trim() == Version + ".0", "Installed file version");
            Check(File.Exists(uninstaller) && File.Exists(Path.Combine(app, "unins000.dat")) && Value(paths) == exe, "App Paths or uninstaller");
            Check(Value(registration, "DisplayName") == "E-Detection" && Value(registration, "DisplayVersion") == Version &&
                Value(registration, "Publisher") == "E-Detection OSS" && Value(registration, "NoRepair") == "1" &&
                Value(registration, "InstallLocation")?.TrimEnd('\\') == app &&
                Value(registration, "UninstallString")?.Trim('"') == uninstaller &&
                Value(registration, "QuietUninstallString")?.Contains(uninstaller, StringComparison.OrdinalIgnoreCase) == true, "Uninstall registration");
            foreach (var file in File.ReadLines(Path.Combine(app, Manifest)))
            {
                using var before = File.OpenRead(Path.Combine(PublishDir, file));
                using var after = File.OpenRead(Path.Combine(app, file));
                Check(SHA256.HashData(before).SequenceEqual(SHA256.HashData(after)), "Installed bytes changed: " + file);
            }
        }
        void Uninstall(bool remove)
        {
            string[] args = ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=" + Path.Combine(Smoke, remove ? "remove.log" : "uninstall.log")];
            Check(Execute(uninstaller, remove ? [.. args, "/RemoveSettings"] : args) == 0, "Uninstall failed");
            // Inno can finish post-uninstall work in its temporary child process.
            var wait = Stopwatch.StartNew();
            while (wait.Elapsed < TimeSpan.FromSeconds(20) &&
                (File.Exists(exe) || Value(paths) != null || Value(registration, "DisplayName") != null || (remove && Directory.Exists(settings))))
                Thread.Sleep(200);
            if (remove && Directory.Exists(settings))
            {
                Console.Error.WriteLine($"Remaining files: {string.Join(", ", Files(settings))}");
                foreach (var line in File.ReadLines(Path.Combine(Smoke, "remove.log")).TakeLast(20))
                    Console.Error.WriteLine(line);
            }
            Check(!File.Exists(exe) && Value(paths) == null && Value(registration, "DisplayName") == null, "Incomplete uninstall");
        }

        var config = Path.Combine(settings, "settings.json");
        const string data = """{"SettingsVersion":10,"CloseToTrayOnClose":false}""";
        File.WriteAllText(config, data);
        Check(Install(app, "install") == 0, "Install failed");
        Check(File.ReadAllText(Path.Combine(Smoke, "install.log")).Contains("chinesesimplified", StringComparison.OrdinalIgnoreCase), "Installer language");
        VerifyInstallation();

        var user = Path.Combine(app, "user.txt");
        var outside = Path.Combine(Smoke, "external.txt");
        var stale = Path.Combine(app, "obsolete.txt");
        foreach (var f in new[] { user, outside, stale, exe }) File.WriteAllText(f, "test");
        Directory.CreateDirectory(Path.Combine(app, @"python-runtime\obsolete-package"));
        File.WriteAllText(Path.Combine(app, @"python-runtime\python.exe"), "obsolete");
        File.AppendAllText(Path.Combine(app, Manifest), "\r\nobsolete.txt\r\n..\\external.txt\r\n");
        Check(Install(app, "repair") == 0 && !File.Exists(stale) && File.ReadAllText(user) == "test" &&
            File.ReadAllText(outside) == "test" && File.ReadAllText(config) == data, "Repair cleanup");
        VerifyInstallation();

        string[] secrets = ["secrets.dat", "secrets.migrated", "secrets.dat.deadbeef.tmp", "secrets.dat.corrupt-20260101-abc"];
        foreach (var f in secrets) File.WriteAllText(Path.Combine(settings, f), "fixture");
        using (var run = hive.CreateSubKey(windows + "Run"))
            run.SetValue(startup, $"\"{exe}\" --background-startup");
        Check(Execute("schtasks.exe", "/Create", "/SC", "ONLOGON", "/TN", task, "/TR", $"\"{exe}\" --background-startup") == 0 && HasTask(), "Create startup task");
        Uninstall(false);
        Check(Value(windows + "Run", startup) == null && !HasTask(), "Startup cleanup");
        Check(File.ReadAllText(config) == data && File.ReadAllText(user) == "test" &&
            secrets.All(f => !File.Exists(Path.Combine(settings, f))), "Default uninstall settings or secrets");
        app = Path.Combine(Smoke, "reinstall");
        exe = Path.Combine(app, Entry);
        uninstaller = Path.Combine(app, "unins000.exe");
        Check(Install(app, "reinstall") == 0 && File.ReadAllText(config) == data, "Reinstall");
        VerifyInstallation();
        Uninstall(true);
        Check(baseline.SequenceEqual(Snapshot()), "Default profile changed");
        Check(!Directory.Exists(settings), "Explicit settings cleanup");
    }
}
