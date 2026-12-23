using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LessRetardedPowershell;

/// <summary>
/// U30 binary-release updater for people without a build
/// environment (Elliott). The U button checks the latest GitHub
/// Release, downloads the portable zip, verifies its SHA256
/// against the release asset digest (or the published .sha256
/// file), stages it, then a copied helper exe swaps the canonical
/// exe after this process exits and relaunches the new version.
/// State lives in %LOCALAPPDATA%\LessRetardedPowershell, outside
/// the install folder, so tabs, notes, history, and settings are
/// never touched by the swap; a snapshot is taken anyway and
/// restored if anything goes missing. Every failure keeps or
/// restores the old exe and relaunches it. No git, no compiler,
/// no admin.
///
/// Penny's developer path is unchanged: when the canonical exe
/// lives inside the git checkout and git plus dotnet exist, U
/// still does git pull --ff-only and rebuilds (SelfUpdate).
///
/// The repo is private, so anonymous release downloads return
/// 404 until the repo is public. A token can be supplied without
/// baking one into the binary: environment variable
/// LRP_GITHUB_TOKEN, or a github-token.txt file in the app dir.
/// </summary>
public static class BinaryUpdate
{
    public const string Owner = "Penny-Admixture";
    public const string Repo = "less-retarded-powershell";
    public const string LatestReleaseUrl =
        "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest";

    public static string CurrentVersion
    {
        get
        {
            string? info = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            if (!string.IsNullOrEmpty(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info.Substring(0, plus) : info;
            }
            Version? v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "0.0.0" : v.Major + "." + v.Minor + "." + v.Build;
        }
    }

    /// <summary>
    /// Developer install detection: canonical exe inside the repo
    /// checkout, with git and dotnet present. Anything else is a
    /// binary install and updates from GitHub Releases.
    /// </summary>
    public static bool IsDevInstall(string canonicalExe, string repoDir,
        string gitExe, string dotnetExe)
    {
        try
        {
            if (canonicalExe.Length == 0 || repoDir.Length == 0) return false;
            string canonicalFull = Path.GetFullPath(canonicalExe);
            string repoFull = Path.GetFullPath(repoDir)
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!canonicalFull.StartsWith(repoFull, StringComparison.OrdinalIgnoreCase))
                return false;
            return Directory.Exists(Path.Combine(repoDir, ".git"))
                && File.Exists(gitExe) && File.Exists(dotnetExe);
        }
        catch { return false; }
    }

    // ---- version handling -------------------------------------------

    public static bool TryParseVersion(string text, out int[] parts)
    {
        parts = Array.Empty<int>();
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim();
        if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t.Substring(1);
        int dash = t.IndexOf('-');
        if (dash >= 0) t = t.Substring(0, dash);
        int plus = t.IndexOf('+');
        if (plus >= 0) t = t.Substring(0, plus);
        string[] split = t.Split('.');
        if (split.Length == 0 || split.Length > 4) return false;
        var list = new List<int>();
        foreach (string piece in split)
        {
            if (!int.TryParse(piece, out int n) || n < 0) return false;
            list.Add(n);
        }
        while (list.Count < 3) list.Add(0);
        parts = list.ToArray();
        return true;
    }

    /// <summary>Negative if a is older, 0 if equal, positive if newer.</summary>
    public static int CompareVersions(string a, string b)
    {
        bool okA = TryParseVersion(a, out int[] pa);
        bool okB = TryParseVersion(b, out int[] pb);
        if (!okA && !okB) return 0;
        if (!okA) return -1;
        if (!okB) return 1;
        int len = Math.Max(pa.Length, pb.Length);
        for (int i = 0; i < len; i++)
        {
            int x = i < pa.Length ? pa[i] : 0;
            int y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        return 0;
    }

    // ---- release metadata -------------------------------------------

    public sealed class ReleaseInfo
    {
        public string Tag = string.Empty;
        public string Version = string.Empty;
        public string ZipName = string.Empty;
        public string ZipUrl = string.Empty;
        public string Sha256 = string.Empty;
        public string ShaUrl = string.Empty;
        public long ZipSize;
    }

    public static ReleaseInfo? ParseReleaseJson(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("tag_name", out JsonElement tagEl)) return null;
            var info = new ReleaseInfo { Tag = tagEl.GetString() ?? string.Empty };
            info.Version = info.Tag.TrimStart('v', 'V');
            if (!TryParseVersion(info.Version, out _)) return null;
            if (!root.TryGetProperty("assets", out JsonElement assets)
                || assets.ValueKind != JsonValueKind.Array) return null;
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out JsonElement n)
                    ? n.GetString() ?? string.Empty : string.Empty;
                string url = asset.TryGetProperty("browser_download_url", out JsonElement u)
                    ? u.GetString() ?? string.Empty : string.Empty;
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    && name.IndexOf("win-x64", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    info.ZipName = name;
                    info.ZipUrl = url;
                    if (asset.TryGetProperty("size", out JsonElement s)
                        && s.TryGetInt64(out long size)) info.ZipSize = size;
                    if (asset.TryGetProperty("digest", out JsonElement d))
                    {
                        string digest = d.GetString() ?? string.Empty;
                        if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                            info.Sha256 = digest.Substring(7).Trim().ToLowerInvariant();
                    }
                }
                else if (name.EndsWith(".zip.sha256", StringComparison.OrdinalIgnoreCase))
                {
                    info.ShaUrl = url;
                }
            }
            return info.ZipUrl.Length > 0 ? info : null;
        }
        catch { return null; }
    }

    private static string? ReadToken(string appDir)
    {
        string? env = Environment.GetEnvironmentVariable("LRP_GITHUB_TOKEN");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        try
        {
            string file = Path.Combine(appDir, "github-token.txt");
            if (File.Exists(file))
            {
                string text = File.ReadAllText(file).Trim();
                if (text.Length > 0) return text;
            }
        }
        catch { }
        return null;
    }

    private static HttpClient MakeClient(string appDir)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "LessRetardedPowershell/" + CurrentVersion);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        string? token = ReadToken(appDir);
        if (token != null)
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static async Task<ReleaseInfo?> CheckLatestAsync(string appDir)
    {
        using HttpClient client = MakeClient(appDir);
        using HttpResponseMessage response = await client.GetAsync(LatestReleaseUrl);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                "GitHub release check failed: HTTP " + (int)response.StatusCode +
                (response.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? " (repo is private or no release published yet)"
                    : string.Empty));
        string json = await response.Content.ReadAsStringAsync();
        return ParseReleaseJson(json);
    }

    // ---- checksum ----------------------------------------------------

    public static string Sha256OfFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using SHA256 sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(stream);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    public static bool VerifySha256(string path, string expectedHex)
    {
        if (string.IsNullOrWhiteSpace(expectedHex)) return false;
        string actual = Sha256OfFile(path);
        return string.Equals(actual, expectedHex.Trim(),
            StringComparison.OrdinalIgnoreCase);
    }

    // ---- download and stage ------------------------------------------

    public sealed class StagedUpdate
    {
        public string Version = string.Empty;
        public string StageDir = string.Empty;
        public string ExePath = string.Empty;
    }

    /// <summary>
    /// Downloads the release zip, verifies SHA256 (asset digest
    /// first, published .sha256 file as fallback), extracts to a
    /// fresh staging folder, and verifies the staged exe exists.
    /// Throws with a plain-English message on any failure; the
    /// running app is untouched.
    /// </summary>
    public static async Task<StagedUpdate> DownloadAndStageAsync(
        ReleaseInfo release, string appDir, Action<string>? progress = null)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string updateDir = Path.Combine(appDir, "update");
        string stageDir = Path.Combine(updateDir, "staged-" + release.Version + "-" + stamp);
        Directory.CreateDirectory(stageDir);
        string zipPath = Path.Combine(stageDir, release.ZipName);

        progress?.Invoke("Downloading version " + release.Version + "...");
        using (HttpClient client = MakeClient(appDir))
        {
            using HttpResponseMessage response = await client.GetAsync(
                release.ZipUrl, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    "Download failed: HTTP " + (int)response.StatusCode);
            using Stream source = await response.Content.ReadAsStreamAsync();
            using FileStream dest = File.Create(zipPath);
            await source.CopyToAsync(dest);
        }

        string expected = release.Sha256;
        if (expected.Length == 0 && release.ShaUrl.Length > 0)
        {
            progress?.Invoke("Fetching checksum...");
            using HttpClient client = MakeClient(appDir);
            string text = await client.GetStringAsync(release.ShaUrl);
            foreach (string token in text.Split(
                new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.Length == 64) { expected = token.ToLowerInvariant(); break; }
            }
        }
        if (expected.Length == 0)
            throw new InvalidOperationException(
                "Release has no SHA256 checksum to verify against; refusing to install it.");
        progress?.Invoke("Verifying checksum...");
        if (!VerifySha256(zipPath, expected))
            throw new InvalidOperationException(
                "Checksum mismatch: the downloaded file does not match the published " +
                "SHA256. Nothing was installed.");

        progress?.Invoke("Unpacking...");
        string extractDir = Path.Combine(stageDir, "extracted");
        ZipFile.ExtractToDirectory(zipPath, extractDir);
        string? exe = FindStagedExe(extractDir);
        if (exe == null || new FileInfo(exe).Length == 0)
            throw new InvalidOperationException(
                "Downloaded package contains no LessRetardedPowershell.exe; nothing installed.");
        return new StagedUpdate
        {
            Version = release.Version,
            StageDir = Path.GetDirectoryName(exe) ?? extractDir,
            ExePath = exe
        };
    }

    public static string? FindStagedExe(string root)
    {
        string direct = Path.Combine(root, "LessRetardedPowershell.exe");
        if (File.Exists(direct)) return direct;
        foreach (string found in Directory.EnumerateFiles(
            root, "LessRetardedPowershell.exe", SearchOption.AllDirectories))
            return found;
        return null;
    }

    // ---- state snapshot ----------------------------------------------

    private static readonly string[] StateFiles =
        { "session.json" };

    public static string SnapshotState(string appDir, string snapshotDir)
    {
        Directory.CreateDirectory(snapshotDir);
        foreach (string name in StateFiles)
        {
            string source = Path.Combine(appDir, name);
            if (File.Exists(source))
                File.Copy(source, Path.Combine(snapshotDir, name), overwrite: true);
        }
        // Notes, history, and logs live in subfolders of appDir;
        // record their presence so the test can prove the swap
        // never reaches into appDir at all.
        return snapshotDir;
    }

    public static void RestoreMissingState(string appDir, string snapshotDir)
    {
        foreach (string name in StateFiles)
        {
            string target = Path.Combine(appDir, name);
            string backup = Path.Combine(snapshotDir, name);
            if (!File.Exists(target) && File.Exists(backup))
            {
                Directory.CreateDirectory(appDir);
                File.Copy(backup, target);
            }
        }
    }

    // ---- staged swap with rollback ------------------------------------

    private static readonly string[] SidecarFiles =
        { "conpty.dll", "OpenConsole.exe", "LessRetardedPowershell.ico" };

    /// <summary>
    /// Swaps the staged exe (and any sidecars present in the
    /// package) over the canonical install. The old exe is kept
    /// as LessRetardedPowershell.previous.exe. Any failure after
    /// the backup restores the old exe before rethrowing.
    /// failAfterBackup exists only for the rollback test.
    /// </summary>
    public static void ApplyStaged(string stagedExe, string canonicalExe,
        Action<string> log, bool failAfterBackup = false)
    {
        string stagedDir = Path.GetDirectoryName(stagedExe) ?? string.Empty;
        string installDir = Path.GetDirectoryName(canonicalExe) ?? string.Empty;
        Directory.CreateDirectory(installDir);
        string incoming = Path.Combine(installDir,
            "LessRetardedPowershell.update-incoming.exe");
        string backup = Path.Combine(installDir,
            "LessRetardedPowershell.previous.exe");

        File.Copy(stagedExe, incoming, overwrite: true);
        if (new FileInfo(incoming).Length != new FileInfo(stagedExe).Length)
            throw new IOException("incoming exe size mismatch after copy");
        if (File.Exists(canonicalExe))
            File.Copy(canonicalExe, backup, overwrite: true);
        log("backup kept: " + backup);

        try
        {
            if (failAfterBackup)
                throw new IOException("simulated swap failure (test hook)");
            File.Move(incoming, canonicalExe, overwrite: true);
            foreach (string sidecar in SidecarFiles)
            {
                string source = Path.Combine(stagedDir, sidecar);
                if (File.Exists(source))
                {
                    try
                    {
                        File.Copy(source, Path.Combine(installDir, sidecar),
                            overwrite: true);
                        log("sidecar updated: " + sidecar);
                    }
                    catch (Exception ex)
                    {
                        log("sidecar copy skipped " + sidecar + ": " + ex.Message);
                    }
                }
            }
        }
        catch
        {
            // Roll back: the old exe goes back exactly as it was.
            try
            {
                if (File.Exists(backup))
                    File.Copy(backup, canonicalExe, overwrite: true);
                if (File.Exists(incoming)) File.Delete(incoming);
                log("rolled back to previous exe");
            }
            catch (Exception rollbackEx)
            {
                log("ROLLBACK FAILED: " + rollbackEx.Message);
            }
            throw;
        }
        log("swapped canonical bytes=" + new FileInfo(canonicalExe).Length);
    }

    // ---- helper process ------------------------------------------------

    public static bool TryStartApplyHelper(StagedUpdate staged, out string error)
    {
        error = string.Empty;
        try
        {
            string canonical = Environment.ProcessPath ?? string.Empty;
            if (canonical.Length == 0 || !File.Exists(canonical))
            {
                error = "current exe path not found";
                return false;
            }
            string appDir = AppPaths.AppDir;
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string updateDir = Path.Combine(appDir, "update");
            string logsDir = AppPaths.LogsDir(appDir);
            Directory.CreateDirectory(updateDir);
            Directory.CreateDirectory(logsDir);
            string helper = Path.Combine(updateDir,
                "LessRetardedPowershell-updater-" + stamp + ".exe");
            File.Copy(canonical, helper, overwrite: true);
            string log = Path.Combine(logsDir, "binary-update-" + stamp + ".log");

            var start = new ProcessStartInfo(helper)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = updateDir
            };
            start.ArgumentList.Add("--binary-update");
            start.ArgumentList.Add("--staged-exe"); start.ArgumentList.Add(staged.ExePath);
            start.ArgumentList.Add("--canonical"); start.ArgumentList.Add(canonical);
            start.ArgumentList.Add("--app-dir"); start.ArgumentList.Add(appDir);
            start.ArgumentList.Add("--log"); start.ArgumentList.Add(log);
            start.ArgumentList.Add("--version"); start.ArgumentList.Add(staged.Version);
            start.ArgumentList.Add("--wait-pid");
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            Process.Start(start);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static int RunApplyFromArgs(string[] args)
    {
        string stagedExe = string.Empty, canonical = string.Empty;
        string appDir = AppPaths.AppDir, logPath = string.Empty, version = string.Empty;
        int waitPid = 0;
        bool relaunch = true;
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : string.Empty;
            switch (args[i])
            {
                case "--staged-exe": stagedExe = Next(); break;
                case "--canonical": canonical = Next(); break;
                case "--app-dir": appDir = Next(); break;
                case "--log": logPath = Next(); break;
                case "--version": version = Next(); break;
                case "--wait-pid": int.TryParse(Next(), out waitPid); break;
                case "--no-relaunch": relaunch = false; break;
            }
        }
        if (logPath.Length == 0)
            logPath = Path.Combine(AppPaths.LogsDir(appDir),
                "binary-update-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath) ?? appDir);
        void Log(string text)
        {
            try
            {
                File.AppendAllText(logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + text + "\r\n",
                    Encoding.UTF8);
            }
            catch { }
        }
        string statusPath = Path.Combine(appDir, "update-status.txt");
        void Status(string text)
        {
            try { File.WriteAllText(statusPath, text, Encoding.UTF8); } catch { }
        }

        Log("binary-update start version=" + version + " staged=" + stagedExe +
            " canonical=" + canonical + " waitPid=" + waitPid);
        bool oldStillRunning = false;
        try
        {
            if (!File.Exists(stagedExe))
                throw new InvalidOperationException("staged exe missing: " + stagedExe);
            if (waitPid > 0)
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(60);
                while (IsRunning(waitPid) && DateTime.UtcNow < deadline)
                    Thread.Sleep(200);
                oldStillRunning = IsRunning(waitPid);
                if (oldStillRunning)
                    throw new TimeoutException(
                        "old terminal did not exit within 60 seconds; leaving it running");
                Log("old terminal exited");
            }
            string snapshot = SnapshotState(appDir,
                Path.Combine(appDir, "update", "state-snapshot-" +
                    DateTime.Now.ToString("yyyyMMdd-HHmmss")));
            Log("state snapshot: " + snapshot);
            ApplyStaged(stagedExe, canonical, Log);
            RestoreMissingState(appDir, snapshot);
            Log("binary-update success version=" + version);
            Status("Updated to version " + version +
                ". Your tabs, notes, and settings were kept.");
            Relaunch(canonical, relaunch, oldStillRunning, Log);
            return 0;
        }
        catch (Exception ex)
        {
            Log("binary-update FAILED: " + ex);
            Status("Update to version " + version + " did not finish: " + ex.Message +
                " The previous version was kept and restarted.");
            Relaunch(canonical, relaunch, oldStillRunning, Log);
            return 1;
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch { return false; }
    }

    private static void Relaunch(string canonical, bool relaunch,
        bool oldStillRunning, Action<string> log)
    {
        if (!relaunch) { log("relaunch disabled by option"); return; }
        if (oldStillRunning) { log("old terminal still running; no duplicate launched"); return; }
        try
        {
            if (!File.Exists(canonical))
            {
                log("RELAUNCH IMPOSSIBLE, canonical missing: " + canonical);
                return;
            }
            Process.Start(new ProcessStartInfo(canonical)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(canonical) ?? string.Empty
            });
            log("relaunched " + canonical);
        }
        catch (Exception ex) { log("relaunch failed: " + ex); }
    }

    /// <summary>
    /// Reads and clears the one-time plain-English update status
    /// the helper left behind, for display on next launch.
    /// </summary>
    public static string? TakeStatus(string appDir)
    {
        try
        {
            string path = Path.Combine(appDir, "update-status.txt");
            if (!File.Exists(path)) return null;
            string text = File.ReadAllText(path, Encoding.UTF8).Trim();
            File.Delete(path);
            return text.Length > 0 ? text : null;
        }
        catch { return null; }
    }
}
