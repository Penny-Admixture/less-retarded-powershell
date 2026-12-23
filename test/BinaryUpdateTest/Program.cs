using System;
using System.IO;
using LessRetardedPowershell;

// U30 binary updater harness. Pure logic plus filesystem swap
// simulation in a fresh temp dir. No network, no real install,
// no Penny or Elliott state touched. Runs on any OS with the
// .NET 8 SDK: dotnet run --project test/BinaryUpdateTest
namespace LessRetardedPowershell
{
    // Minimal stand-in for AppPaths (the real one lives in
    // AppState.cs, which pulls in WinForms-adjacent drawing).
    public static class AppPaths
    {
        public static string AppDir => Path.Combine(
            Path.GetTempPath(), "lrp-binary-update-test-appdir");
        public static string LogsDir(string appDir) => Path.Combine(appDir, "logs");
    }
}

internal static class Program
{
    private static int _failures;
    private static int _checks;

    private static void Check(string name, bool ok)
    {
        _checks++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) _failures++;
    }

    private static int Main()
    {
        // Version compare.
        Check("0.30.0 newer than 0.29.0",
            BinaryUpdate.CompareVersions("0.30.0", "0.29.0") > 0);
        Check("v prefix ignored",
            BinaryUpdate.CompareVersions("v0.30.0", "0.30.0") == 0);
        Check("older is older",
            BinaryUpdate.CompareVersions("0.9.9", "0.30.0") < 0);
        Check("missing parts are zero",
            BinaryUpdate.CompareVersions("1.0", "1.0.0") == 0);
        Check("prerelease suffix ignored",
            BinaryUpdate.CompareVersions("0.31.0-beta", "0.30.0") > 0);
        Check("garbage never newer",
            BinaryUpdate.CompareVersions("banana", "0.30.0") < 0);

        // Release JSON parsing and asset selection.
        string json = "{"
            + "\"tag_name\":\"v0.31.0\","
            + "\"assets\":["
            + "{\"name\":\"notes.txt\",\"browser_download_url\":\"https://example.invalid/notes.txt\"},"
            + "{\"name\":\"LessRetardedPowershell-v0.31.0-win-x64.zip\","
            + "\"browser_download_url\":\"https://example.invalid/app.zip\","
            + "\"size\":12345,"
            + "\"digest\":\"sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"},"
            + "{\"name\":\"LessRetardedPowershell-v0.31.0-win-x64.zip.sha256\","
            + "\"browser_download_url\":\"https://example.invalid/app.zip.sha256\"}"
            + "]}";
        BinaryUpdate.ReleaseInfo? release = BinaryUpdate.ParseReleaseJson(json);
        Check("release parsed", release != null);
        Check("release version", release != null && release.Version == "0.31.0");
        Check("zip asset picked", release != null
            && release.ZipUrl == "https://example.invalid/app.zip");
        Check("digest captured lowercased", release != null
            && release.Sha256 == new string('a', 64));
        Check("sha file url captured", release != null
            && release.ShaUrl.EndsWith(".sha256"));
        Check("garbage json refused", BinaryUpdate.ParseReleaseJson("nope") == null);
        Check("no zip refused", BinaryUpdate.ParseReleaseJson(
            "{\"tag_name\":\"v1.0.0\",\"assets\":[]}") == null);

        string root = Path.Combine(Path.GetTempPath(),
            "lrp-binary-update-test-" + Guid.NewGuid().ToString("N"));
        string install = Path.Combine(root, "install");
        string staged = Path.Combine(root, "staged");
        string appDir = Path.Combine(root, "appdata");
        Directory.CreateDirectory(install);
        Directory.CreateDirectory(staged);
        Directory.CreateDirectory(Path.Combine(appDir, "notes"));
        string canonical = Path.Combine(install, "LessRetardedPowershell.exe");
        string stagedExe = Path.Combine(staged, "LessRetardedPowershell.exe");
        File.WriteAllText(canonical, "OLD-EXE");
        File.WriteAllText(stagedExe, "NEW-EXE-LONGER");
        File.WriteAllText(Path.Combine(staged, "LessRetardedPowershell.ico"), "ICON");

        // State that must survive: session, a note, history.
        File.WriteAllText(Path.Combine(appDir, "session.json"), "{\"tabs\":[1,2]}");
        File.WriteAllText(Path.Combine(appDir, "notes", "tab1.txt"), "keep me");
        string snapshot = BinaryUpdate.SnapshotState(appDir,
            Path.Combine(root, "snapshot"));
        Check("snapshot has session",
            File.Exists(Path.Combine(snapshot, "session.json")));

        // Checksum: match passes, mismatch refuses.
        string hash = BinaryUpdate.Sha256OfFile(stagedExe);
        Check("checksum match", BinaryUpdate.VerifySha256(stagedExe, hash));
        Check("checksum mismatch refused",
            !BinaryUpdate.VerifySha256(stagedExe, new string('0', 64)));
        Check("empty checksum refused",
            !BinaryUpdate.VerifySha256(stagedExe, string.Empty));

        // Successful staged swap.
        BinaryUpdate.ApplyStaged(stagedExe, canonical, _ => { });
        Check("swap installed new exe", File.ReadAllText(canonical) == "NEW-EXE-LONGER");
        Check("backup kept old exe", File.ReadAllText(Path.Combine(install,
            "LessRetardedPowershell.previous.exe")) == "OLD-EXE");
        Check("sidecar copied",
            File.Exists(Path.Combine(install, "LessRetardedPowershell.ico")));
        Check("state untouched by swap",
            File.ReadAllText(Path.Combine(appDir, "session.json")) == "{\"tabs\":[1,2]}"
            && File.ReadAllText(Path.Combine(appDir, "notes", "tab1.txt")) == "keep me");

        // Rollback simulation: failure after backup restores old.
        File.WriteAllText(canonical, "OLD-EXE");
        bool threw = false;
        try
        {
            BinaryUpdate.ApplyStaged(stagedExe, canonical, _ => { },
                failAfterBackup: true);
        }
        catch { threw = true; }
        Check("simulated failure threw", threw);
        Check("rollback restored old exe", File.ReadAllText(canonical) == "OLD-EXE");
        Check("no incoming left behind", !File.Exists(Path.Combine(install,
            "LessRetardedPowershell.update-incoming.exe")));

        // Missing state restored from snapshot; present state kept.
        File.Delete(Path.Combine(appDir, "session.json"));
        BinaryUpdate.RestoreMissingState(appDir, snapshot);
        Check("missing session restored",
            File.ReadAllText(Path.Combine(appDir, "session.json")) == "{\"tabs\":[1,2]}");

        // Dev-install detection: inside checkout with git+dotnet
        // is Penny path; anywhere else is binary path.
        string repo = Path.Combine(root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(Path.Combine(repo, "publish"));
        string fakeGit = Path.Combine(root, "git.exe");
        string fakeDotnet = Path.Combine(root, "dotnet.exe");
        File.WriteAllText(fakeGit, "x");
        File.WriteAllText(fakeDotnet, "x");
        Check("dev install detected", BinaryUpdate.IsDevInstall(
            Path.Combine(repo, "publish", "LessRetardedPowershell.exe"),
            repo, fakeGit, fakeDotnet));
        Check("portable install is binary path", !BinaryUpdate.IsDevInstall(
            canonical, repo, fakeGit, fakeDotnet));
        Check("no build env is binary path", !BinaryUpdate.IsDevInstall(
            Path.Combine(repo, "publish", "LessRetardedPowershell.exe"),
            repo, Path.Combine(root, "missing-git.exe"), fakeDotnet));

        // One-time status file.
        File.WriteAllText(Path.Combine(appDir, "update-status.txt"), "Updated.");
        Check("status read once",
            BinaryUpdate.TakeStatus(appDir) == "Updated."
            && BinaryUpdate.TakeStatus(appDir) == null);

        Console.WriteLine("RESULT " + (_checks - _failures) + "/" + _checks);
        return _failures == 0 ? 0 : 1;
    }
}
