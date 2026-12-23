using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Drawing;

namespace LessRetardedPowershell;

/// <summary>
/// App-wide data locations. Session, history, and per-tab logs all
/// live under %LOCALAPPDATA%\LessRetardedPowershell (the same folder
/// the per-tab logs already use).
/// </summary>
public static class AppPaths
{
    /// <summary>
    /// Test override for the app dir. The ControlTest harness points
    /// this at a fresh temp dir so a harness run never touches the
    /// real session/history/logs. Null (the app's normal state) means
    /// the real %LOCALAPPDATA% path. Set once, before any control is
    /// created; never changed by the app itself.
    /// </summary>
    internal static string? AppDirOverride { get; set; }

    public static string AppDir => AppDirOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LessRetardedPowershell");

    public static string LogsDir(string appDir) => Path.Combine(appDir, "logs");
}

/// <summary>One tab in the saved session: where it runs, what it is called.</summary>
public sealed class SessionTab
{
    // U19 stable identity. Title, order, and directory are all
    // allowed to change; this GUID is what owns the tab history.
    // Missing in pre-U19 session files and assigned on load.
    public string Id { get; set; } = string.Empty;
    public string Directory { get; set; } = string.Empty;
    public string Title { get; set; } = "PowerShell";
    // U23 tab color, as #RRGGBB. Empty in pre-U23 sessions;
    // MainForm assigns an unused palette color on restore.
    public string Color { get; set; } = string.Empty;
}

/// <summary>The saved session: every open tab, in order.</summary>
public sealed class SessionData
{
    public int Version { get; set; } = 1;
    public List<SessionTab> Tabs { get; set; } = new List<SessionTab>();
    // U21 sidecar note panel. Absent in pre-U21 session files, so
    // the initializers are the first-run state: panel shown.
    public bool NoteVisible { get; set; } = true;
    // Legacy absolute width, kept for pre-U23 sessions and as a
    // readable record of the last laid-out width.
    public int NoteWidth { get; set; } = 420;
    // U23: the divider is a ratio of window width (Penny
    // screenshot default: terminal about 60%, note about 40%),
    // so dragging it survives restart, update, and window resize.
    // Zero means a pre-U23 file: MainForm migrates NoteWidth
    // against the current window width once, then saves this.
    public double NoteWidthRatio { get; set; } = 0;
}

/// <summary>
/// Persists the open tabs (directory + title each) to session.json.
/// Written temp-file + move so a crash mid-write never leaves a torn
/// file. A missing, corrupt, or wrong-version file loads as null and
/// the app just opens its default single tab — never crash, never
/// drop the user into an error box.
/// </summary>
public sealed class SessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _sessionPath;

    public SessionStore(string appDir)
    {
        _sessionPath = Path.Combine(appDir, "session.json");
    }

    public string SessionPath => _sessionPath;

    public SessionData? Load()
    {
        try
        {
            if (!File.Exists(_sessionPath))
                return null;
            string json = File.ReadAllText(_sessionPath, Encoding.UTF8);
            SessionData? data = JsonSerializer.Deserialize<SessionData>(json, JsonOptions);
            if (data == null || data.Version != 1 || data.Tabs == null)
                return null;
            // Pre-U19 tabs have no identity. Give each one a fresh
            // GUID, and also repair invalid or duplicate IDs so two
            // tabs can never share a history file. MainForm saves the
            // completed session after restore, making these IDs stable
            // from then on. No legacy command is attributed here.
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SessionTab tab in data.Tabs)
            {
                if (!Guid.TryParse(tab.Id, out Guid parsed)
                    || parsed == Guid.Empty
                    || !used.Add(parsed.ToString("D")))
                {
                    parsed = Guid.NewGuid();
                    used.Add(parsed.ToString("D"));
                }
                tab.Id = parsed.ToString("D");
            }
            return data;
        }
        catch
        {
            return null;
        }
    }

    public void Save(SessionData data)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_sessionPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(data, JsonOptions);
            string temp = _sessionPath + ".tmp";
            File.WriteAllText(temp, json, Encoding.UTF8);
            File.Move(temp, _sessionPath, overwrite: true);
        }
        catch
        {
            // Saving the session must never break the terminal.
        }
    }

    /// <summary>
    /// A tab whose shell exited gets " (exited)" appended to its
    /// title on screen. That suffix must never be saved: a dead tab
    /// restores with its live name, not the exited one.
    /// </summary>
    public static string StripExitedSuffix(string title)
    {
        const string suffix = " (exited)";
        if (title.EndsWith(suffix, StringComparison.Ordinal))
            return title.Substring(0, title.Length - suffix.Length);
        return title;
    }
}

/// <summary>
/// Persists one tab command history to histories/<tab-guid>.txt:
/// one command per line, escaped so backslashes and line breaks
/// inside a command survive the round trip. Appended live on every
/// submit; capped at the most recent 10,000 entries on load (that
/// tab file is rewritten if trimmed). The pre-U19 shared history.txt
/// is deliberately never read or written here: it has no tab
/// attribution, so seeding from it would recreate the bug. It stays
/// untouched on disk. Dedup lives in TerminalControl.SubmitInputLine.
/// </summary>
public sealed class HistoryStore
{
    public const int MaxEntries = 10000;

    private readonly string _historyPath;

    public HistoryStore(string appDir, string tabId)
    {
        if (!Guid.TryParse(tabId, out Guid parsed) || parsed == Guid.Empty)
            parsed = Guid.NewGuid();
        TabId = parsed.ToString("D");
        _historyPath = Path.Combine(appDir, "histories", TabId + ".txt");
    }

    public string TabId { get; }

    public string HistoryPath => _historyPath;

    public List<string> Load()
    {
        var entries = new List<string>();
        try
        {
            if (!File.Exists(_historyPath))
                return entries;
            foreach (string rawLine in File.ReadLines(_historyPath, Encoding.UTF8))
                entries.Add(Unescape(rawLine));
        }
        catch
        {
            return entries;
        }
        if (entries.Count > MaxEntries)
        {
            entries.RemoveRange(0, entries.Count - MaxEntries);
            Rewrite(entries);
        }
        return entries;
    }

    public void Append(string command)
    {
        if (command.Length == 0)
            return;
        try
        {
            string? dir = Path.GetDirectoryName(_historyPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.AppendAllText(_historyPath, Escape(command) + "\n", Encoding.UTF8);
        }
        catch
        {
            // History must never break the terminal.
        }
    }

    /// <summary>
    /// Seed a newly duplicated tab with a snapshot of its source.
    /// Called before the duplicate control exists; after that the
    /// two files and in-memory lists diverge independently.
    /// </summary>
    public void ReplaceAll(IEnumerable<string> entries)
    {
        var copy = new List<string>(entries);
        if (copy.Count > MaxEntries)
            copy.RemoveRange(0, copy.Count - MaxEntries);
        Rewrite(copy);
    }

    private void Rewrite(List<string> entries)
    {
        try
        {
            var sb = new StringBuilder();
            foreach (string entry in entries)
            {
                sb.Append(Escape(entry));
                sb.Append('\n');
            }
            string? dir = Path.GetDirectoryName(_historyPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(_historyPath, sb.ToString(), Encoding.UTF8);
        }
        catch
        {
        }
    }

    /// <summary>Escape one command to one line: \ -> \\, CR -> \r, LF -> \n.</summary>
    public static string Escape(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (c == '\\')
                sb.Append("\\\\");
            else if (c == '\r')
                sb.Append("\\r");
            else if (c == '\n')
                sb.Append("\\n");
            else
                sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Inverse of Escape. An unknown \x sequence is kept literally.</summary>
    public static string Unescape(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c != '\\' || i + 1 >= value.Length)
            {
                sb.Append(c);
                continue;
            }
            char next = value[i + 1];
            if (next == '\\')
            {
                sb.Append('\\');
                i++;
            }
            else if (next == 'r')
            {
                sb.Append('\r');
                i++;
            }
            else if (next == 'n')
            {
                sb.Append('\n');
                i++;
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}

/// <summary>
/// U21 per-tab sidecar note: one plain text file per stable tab
/// GUID at notes/<tab-guid>.txt, beside histories/. Title, order,
/// and directory never own the note, so rename, reorder, cd, and
/// dead-shell restart all keep it. Writes are temp-file + move so a
/// crash mid-write never leaves a torn note. Closing a tab never
/// deletes its note file: an orphan text file is cheap, a silently
/// destroyed note is not. A duplicate tab is seeded with a snapshot
/// under its own new GUID, then the two diverge, exactly like U19
/// history.
/// </summary>
public sealed class NoteStore
{
    private readonly string _notePath;

    public NoteStore(string appDir, string tabId)
    {
        if (!Guid.TryParse(tabId, out Guid parsed) || parsed == Guid.Empty)
            parsed = Guid.NewGuid();
        TabId = parsed.ToString("D");
        _notePath = Path.Combine(appDir, "notes", TabId + ".txt");
    }

    public string TabId { get; }

    public string NotePath => _notePath;

    public string Load()
    {
        try
        {
            return File.Exists(_notePath)
                ? File.ReadAllText(_notePath, Encoding.UTF8)
                : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Save(string text)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_notePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string temp = _notePath + ".tmp";
            File.WriteAllText(temp, text, Encoding.UTF8);
            File.Move(temp, _notePath, overwrite: true);
        }
        catch
        {
            // A note save must never break the terminal. The text
            // stays in the editor and the next edit retries.
        }
    }
}


/// <summary>
/// U23 tab color coding. Palette is chosen for Penny protan
/// vision: steps separate by lightness and blue/yellow balance,
/// never by red-versus-green alone, and every fill gets black or
/// white text by measured luminance so tab and note titles stay
/// readable. Colors persist per tab in session.json as #RRGGBB.
/// </summary>
public static class TabColors
{
    public static readonly (string Name, string Hex)[] Palette =
    {
        // U25 exact spec: 7 swatches in the tab right-click
        // menu, below Save Log As, above Start with Windows.
        ("yellow", "#FFD400"),
        ("sky blue", "#00B0FF"),
        ("mint", "#69F0AE"),
        ("lavender", "#B388FF"),
        ("pink", "#FF7EB6"),
        ("amber", "#FFAB40"),
        ("teal", "#00E5CC"),
    };

    public static bool IsPaletteColor(string? hex)
    {
        if (string.IsNullOrEmpty(hex))
            return false;
        foreach (var c in Palette)
            if (string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static Color Parse(string? hex)
    {
        if (!string.IsNullOrEmpty(hex) && hex.Length == 7 && hex[0] == '#'
            && int.TryParse(hex.Substring(1),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,
                out int rgb))
            return Color.FromArgb(255, (rgb >> 16) & 255,
                (rgb >> 8) & 255, rgb & 255);
        return Color.FromArgb(26, 34, 48);
    }

    public static Color TextOn(Color fill)
    {
        // Relative luminance; bright fills take black text.
        double lum = 0.2126 * fill.R + 0.7152 * fill.G + 0.0722 * fill.B;
        return lum > 140 ? Color.Black : Color.White;
    }

    /// <summary>
    /// Random color not used by any open tab. Only when every
    /// palette color is already used at least once does it pick
    /// from the whole palette.
    /// </summary>
    public static string PickUnused(IEnumerable<string> used, Random? random = null)
    {
        // U25: random among unused colors until all 7 are in
        // use, then random among the least-used colors.
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Palette) counts[c.Hex] = 0;
        foreach (string hex in used)
            if (IsPaletteColor(hex)) counts[hex.ToUpperInvariant()]++;
        int min = int.MaxValue;
        foreach (var c in Palette) min = Math.Min(min, counts[c.Hex]);
        var candidates = new List<string>();
        foreach (var c in Palette)
            if (counts[c.Hex] == min) candidates.Add(c.Hex);
        Random rng = random ?? Random.Shared;
        return candidates[rng.Next(candidates.Count)];
    }
}
