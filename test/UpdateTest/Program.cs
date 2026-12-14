using System;
using System.IO;
using System.Threading;
using LessRetardedPowershell;

// U13 headless updater harness. This exe also plays fake git and
// fake dotnet when the updater calls it, controlled by env vars.
// It proves success swap plus relaunch, pull failure preserving and
// relaunching the old exe, and build failure doing the same. All
// files live in a fresh temp dir. Penny terminal is never touched.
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

    private static int Main(string[] args)
    {
        if (Array.IndexOf(args, "pull") >= 0)
        {
            Console.WriteLine("fake git " + string.Join(" ", args));
            return Environment.GetEnvironmentVariable("LRP_FAKE_GIT_FAIL") == "1" ? 2 : 0;
        }
        if (args.Length > 0 && args[0] == "publish")
        {
            Console.WriteLine("fake dotnet " + string.Join(" ", args));
            if (Environment.GetEnvironmentVariable("LRP_FAKE_BUILD_FAIL") == "1") return 3;
            int at = Array.IndexOf(args, "-o");
            string dir = args[at + 1];
            Directory.CreateDirectory(dir);
            string source = Environment.GetEnvironmentVariable("LRP_TEST_EXE") ?? Environment.ProcessPath ?? "";
            File.Copy(source, Path.Combine(dir, "LessRetardedPowershell.exe"), true);
            File.AppendAllText(Path.Combine(dir, "LessRetardedPowershell.exe"), "NEWBUILD");
            return 0;
        }
        string? marker = Environment.GetEnvironmentVariable("LRP_RELAUNCH_MARKER");
        if (args.Length == 0 && !string.IsNullOrEmpty(marker))
        {
            File.WriteAllText(marker, "relaunched");
            return 0;
        }

        string self = Environment.ProcessPath ?? "";
        string root = Path.Combine(Path.GetTempPath(), "lrp-update-test-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("LRP_TEST_EXE", self);
        Console.WriteLine("root=" + root);

        RunCase(root, self, "success", false, false, 0, true);
        RunCase(root, self, "pull-fail", true, false, 1, false);
        RunCase(root, self, "build-fail", false, true, 1, false);

        Console.WriteLine("RESULT " + (_checks - _failures) + "/" + _checks);
        return _failures == 0 ? 0 : 1;
    }

    private static void RunCase(string root, string self, string name,
        bool gitFail, bool buildFail, int expected, bool expectNew)
    {
        string dir = Path.Combine(root, name);
        string repo = Path.Combine(dir, "repo");
        string app = Path.Combine(dir, "app");
        string publish = Path.Combine(repo, "publish");
        Directory.CreateDirectory(Path.Combine(repo, "src", "LessRetardedPowershell", "assets"));
        Directory.CreateDirectory(publish);
        Directory.CreateDirectory(app);
        string canonical = Path.Combine(publish, "LessRetardedPowershell.exe");
        File.Copy(self, canonical);
        long oldBytes = new FileInfo(canonical).Length;
        string marker = Path.Combine(dir, "relaunched.txt");
        string dirty = Path.Combine(repo, "dirty-icon.txt");
        File.WriteAllText(dirty, "keep me");
        Environment.SetEnvironmentVariable("LRP_FAKE_GIT_FAIL", gitFail ? "1" : "0");
        Environment.SetEnvironmentVariable("LRP_FAKE_BUILD_FAIL", buildFail ? "1" : "0");
        Environment.SetEnvironmentVariable("LRP_RELAUNCH_MARKER", marker);

        string log = Path.Combine(app, "logs", "update-test.log");
        int code = SelfUpdate.Run(new SelfUpdate.Options
        {
            Repo = repo,
            CanonicalExe = canonical,
            AppDir = app,
            LogPath = log,
            GitExe = self,
            DotnetExe = self,
            WaitPid = 0,
            Relaunch = true
        });
        for (int i = 0; i < 50 && !File.Exists(marker); i++) Thread.Sleep(100);
        string text = File.Exists(log) ? File.ReadAllText(log) : "";
        Check(name + " exit", code == expected);
        Check(name + " canonical exists", File.Exists(canonical));
        Check(name + " canonical content", expectNew
            ? new FileInfo(canonical).Length == oldBytes + 8
            : new FileInfo(canonical).Length == oldBytes);
        Check(name + " relaunched", File.Exists(marker));
        Check(name + " dirty file untouched", File.ReadAllText(dirty) == "keep me");
        Check(name + " verbose log", text.Contains("git") || text.Contains("fake"));
        Check(name + " ff-only logged", text.Contains("pull --ff-only"));
        if (expectNew)
            Check(name + " backup kept", File.Exists(Path.Combine(publish, "LessRetardedPowershell.previous.exe")));
        Console.WriteLine("--- " + name + " log ---");
        Console.WriteLine(text);
    }
}
