using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EDetection.Desktop.Services;

namespace EDetection.Build;

internal static partial class Program
{
    private const string Project = "desktop/EDetection.Desktop/EDetection.Desktop.csproj";
    private const string Installer = "E-Detection-Setup.exe";
    private const string Entry = "E-Detection.exe";
    private const string Manifest = "install-files.txt";
    private static readonly string BasePath = Env("GITHUB_ACTIONS") == "true" ? "artifacts/desktop/win-x64" : "artifacts/desktop/local-win-x64";
    private static readonly string PublishDir = Path.GetFullPath(BasePath + "/publish");
    private static readonly string Output = Path.GetFullPath(BasePath + "/installer");
    private static readonly string Setup = Path.Combine(Output, Installer);
    private static readonly string Smoke = Path.Combine(Path.GetTempPath(), "E-Detection-Desktop-InstallerSmoke");
    private static string Version => XDocument.Load(Project).Descendants("Version").First().Value;
    private static string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "";

    private static void Main(string[] args)
    {
        Check(File.Exists(Project), "Run from repository root");
        switch (args)
        {
            case ["publish"]: Publish(); break;
            case ["health"]: Health(PublishDir); break;
            case ["fixture"]: Fixture(); break;
            case ["setup"]:
                Health(PublishDir);
                Fresh(Output);
                Run(Env("ISCC"), "/DSourceDir=" + PublishDir, "/DOutputDir=" + Output,
                    "/DAppVersion=" + Version, "/DRuntimeIdentifier=win-x64",
                    "/DUnsafeInstallRootOverride=" + (Env("GITHUB_ACTIONS") == "true" ? Path.Combine(Smoke, "UnsafeRoot") : ""),
                    Path.GetFullPath("desktop/installer/E-Detection.Desktop.iss"));
                Check(File.Exists(Setup), Setup);
                break;
            case ["installer-test"]: InstallerTest(); break;
            case ["sign-app"]: Sign(Path.Combine(PublishDir, Entry)); break;
            case ["sign-setup"]: Sign(Setup); break;
            case ["manifest", var tag, var digest]: Export(tag, digest); break;
            default: throw new ArgumentException("publish | health | fixture | setup | installer-test | sign-app | sign-setup | manifest TAG SHA256");
        }
        Console.WriteLine($"PASS {args[0]}");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    private static string Run(string tool, params string[] args)
    {
        var capture = tool is "git" or "gh";
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = capture };
        if (capture) start.StandardOutputEncoding = Encoding.UTF8;
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var p = Process.Start(start)!;
        var result = capture ? p.StandardOutput.ReadToEnd().Trim() : "";
        p.WaitForExit();
        Check(p.ExitCode == 0, $"{tool} exited {p.ExitCode}");
        return result;
    }

    // Never recursively clean a caller's previous build or follow a redirected output.
    private static void Fresh(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            Check(dir.LinkTarget == null, $"Redirected directory: {dir}");
        Check(!Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any(), $"Use an empty directory: {path}");
        Directory.CreateDirectory(path);
    }

    private static void Publish()
    {
        Fresh(PublishDir);
        Run("dotnet", "publish", Project, "-c", "Release", "-r", "win-x64", "--self-contained", "true", "--no-restore", "-m:1", "-nr:false", "-p:UseSharedCompilation=false", "-o", PublishDir);
        foreach (var file in new[] { "desktop/config.json", "LICENSE", "docs/THIRD-PARTY-NOTICES.md" })
            File.Copy(file, Path.Combine(PublishDir, Path.GetFileName(file)), true);
        File.WriteAllLines(Path.Combine(PublishDir, "release-info.txt"), [
            "E-Detection", $"Version={Version}", "RuntimeIdentifier=win-x64", "Configuration=Release",
            "DetectionBackend=native", $"GitCommit={Run("git", "rev-parse", "--short", "HEAD")}",
            $"GitCommitFull={Run("git", "rev-parse", "HEAD")}", $"GitDirty={(Run("git", "status", "--porcelain").Length != 0 ? "true" : "false")}",
            $"PublishedAt={DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}", $"EntryPoint={Entry}", $"RecommendedInstaller={Installer}",
            "PackageContents=Native C# + .NET runtime only",
            "CodeSigning=Consult the matching GitHub Release.", "ChecksumTrust=SHA-256 verifies file integrity, not publisher identity."
        ]);
        File.WriteAllText(Path.Combine(PublishDir, "INSTALL.txt"),
            $"E-Detection {Version}\nRun {Installer} to install, update or repair. Uninstall from Windows Settings > Installed apps.\n");
        File.WriteAllLines(Path.Combine(PublishDir, Manifest), Files(PublishDir).Order(StringComparer.OrdinalIgnoreCase).ToArray(), Encoding.UTF8);
        Health(PublishDir);
    }

    private static IEnumerable<string> Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file)).Where(file => file != Manifest);

    private static IEnumerable<string> Resources()
    {
        var source = Path.GetDirectoryName(Project)!;
        return Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(source, file))
            .Where(file => !file.StartsWith(@"bin\") && !file.StartsWith(@"obj\"))
            .Select(file => Path.ChangeExtension(file, ".xbf"));
    }

    private static void Health(string root, bool installed = false)
    {
        Check(DesktopPackageHealth.BuildPackageText(root) == "应用文件完整", $"Incomplete package: {root}");
        var files = Files(root).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in Resources()) Check(files.Contains(resource), resource);
        foreach (var name in new[] { "python-runtime", "python-wheelhouse", "core", "e_detection", "pyproject.toml", "requirements.txt", "requirements-runtime.lock" })
            Check(!Path.Exists(Path.Combine(root, name)), name);
        foreach (var file in files)
            Check(!Regex.IsMatch(file, @"(?i)\.(ps1|psm1|psd1|pyc|pyo)$|(^|\\)__pycache__\\"), file);
        var backend = File.ReadLines(Path.Combine(root, "release-info.txt")).Where(s => s.StartsWith("DetectionBackend=", StringComparison.OrdinalIgnoreCase));
        Check(backend.SequenceEqual(["DetectionBackend=native"]), "Unexpected backend");
        var entries = File.ReadAllLines(Path.Combine(root, Manifest));
        Check(entries.All(files.Contains) && entries.Distinct(StringComparer.OrdinalIgnoreCase).Count() == entries.Length, "Invalid install manifest");
        if (installed)
            Check(entries.SequenceEqual(File.ReadLines(Path.Combine(PublishDir, Manifest))), "Installed manifest changed");
        else Check(files.SetEquals(entries), "Unlisted package file");
    }

    private static void Fixture()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            foreach (var name in Files(PublishDir))
            {
                var target = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, "");
            }
            var info = Path.Combine(root, "release-info.txt");
            File.Copy(Path.Combine(PublishDir, "release-info.txt"), info, true);
            File.Copy(Path.Combine(PublishDir, Manifest), Path.Combine(root, Manifest));
            Health(root);
            void Reject()
            {
                try { Health(root); }
                catch (InvalidDataException) { return; }
                throw new InvalidOperationException("Accepted broken package");
            }
            foreach (var file in new[] { Entry, "EDetection.NativeCore.dll", "Views/SettingsView.xbf" })
            {
                File.Delete(Path.Combine(root, file));
                Reject();
                File.WriteAllText(Path.Combine(root, file), "");
            }
            foreach (var file in new[] { "foreign.txt", "legacy.ps1", "test.pyc", "requirements.txt" })
            {
                File.WriteAllText(Path.Combine(root, file), "");
                Reject();
                File.Delete(Path.Combine(root, file));
            }
            File.AppendAllText(Path.Combine(root, Manifest), @"..\other.txt");
            Reject();
            File.Copy(Path.Combine(PublishDir, Manifest), Path.Combine(root, Manifest), true);
            File.WriteAllText(info, "DetectionBackend=python");
            Reject();
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Sign(string path)
    {
        var password = Env("WINDOWS_CODE_SIGNING_PFX_PASSWORD");
        var timestamp = Env("WINDOWS_CODE_SIGNING_TIMESTAMP_URL");
        Check(password.Length != 0, "Missing signing password");
        var sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Windows Kits\10\bin");
        var tool = Directory.GetDirectories(sdk).OrderDescending().Select(d => Path.Combine(d, @"x64\signtool.exe")).First(File.Exists);
        var temp = Directory.CreateTempSubdirectory();
        var key = Path.Combine(temp.FullName, "sign.pfx");
        try
        {
            File.WriteAllBytes(key, Convert.FromBase64String(Env("WINDOWS_CODE_SIGNING_PFX_BASE64")));
            Run(tool, "sign", "/f", key, "/p", password, "/fd", "SHA256", "/td", "SHA256", "/tr",
                timestamp.Length == 0 ? "http://timestamp.digicert.com" : timestamp, path);
            Run(tool, "verify", "/pa", "/tw", path);
        }
        finally { File.Delete(key); temp.Delete(); }
    }

    private static void Export(string tag, string digest)
    {
        const string repo = "osGex0o0II/E-Detection";
        Check(Regex.IsMatch(tag, @"^v[0-9]+\.[0-9]+\.[0-9]+\z") && Regex.IsMatch(digest, @"^[A-Fa-f0-9]{64}\z"), "Invalid tag or digest");
        using var json = JsonDocument.Parse(Run("gh", "api", $"repos/{repo}/releases/latest"));
        var release = json.RootElement;
        var asset = release.GetProperty("assets").EnumerateArray().Single();
        var size = asset.GetProperty("size").GetInt64();
        var url = $"https://github.com/{repo}/releases/download/{tag}/{Installer}";
        var hash = "sha256:" + digest.ToLowerInvariant();
        Check(release.GetProperty("immutable").GetBoolean() && release.GetProperty("tag_name").GetString() == tag &&
            asset.GetProperty("name").GetString() == Installer && asset.GetProperty("browser_download_url").GetString() == url &&
            size > 0 && asset.GetProperty("digest").GetString() == hash, "Latest release does not match the tested installer");
        var manifest = new
        {
            tag_name = tag,
            published_at = release.GetProperty("published_at").GetDateTimeOffset().ToUniversalTime().ToString("o"),
            immutable = true,
            body = release.GetProperty("body").GetString()!.Split("[完整更新日志]")[0].Trim(),
            assets = new[] { new { name = Installer, size, digest = hash, browser_download_url = url } }
        };
        Directory.CreateDirectory("updates");
        File.WriteAllText("updates/latest.json", JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }
}
