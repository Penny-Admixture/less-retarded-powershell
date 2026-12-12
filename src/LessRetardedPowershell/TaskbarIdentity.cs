using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LessRetardedPowershell;

/// <summary>
/// Full taskbar treatment (U8), per
/// ~/workspace/bridge-kit/TASKBAR-TREATMENT.md — all five steps:
///
/// 1. Process AppUserModelID, before any window exists.
/// 2. Icon on the app AND the window (a real multi-size .ico,
///    with a code-drawn fallback mark — never a null icon).
/// 3. Per-window property store (ID, relaunch icon, relaunch
///    display name, relaunch command) via SHGetPropertyStoreForWindow.
/// 4. Start Menu shortcut with the ID stamped in its own property
///    store, created/verified on every startup.
/// 5. Every step logs its success or failure to identity.log —
///    never silent.
///
/// Every method is best-effort and never throws: a failed identity
/// step must never stop the app starting, it just gets logged.
/// The icon's canonical bytes live in the repo as base64 text
/// (assets/LessRetardedPowershell.ico.b64 — the push path rejects
/// binary .ico); the build decodes it to assets/*.ico before
/// publishing, and it is also embedded as a resource when present.
/// </summary>
internal static class TaskbarIdentity
{
    public const string AppId = "PennyAdmixture.LessRetardedPowershell";
    public const string AppName = "Less Retarded Powershell";
    public const string ShortcutFileName = "Less Retarded Powershell.lnk";
    public const string IconFileName = "LessRetardedPowershell.ico";

    // Test overrides for the harness: point the Start Menu folder at
    // a temp dir so a harness run never touches the real Start Menu.
    // Null (the app's normal state) means the real folders.
    internal static string? StartMenuFolderOverride { get; set; }

    private static readonly Guid PropertySetId =
        new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    private static readonly Guid IID_IPropertyStore =
        new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");

    private const ushort VtLpwstr = 31;

    private static PROPERTYKEY KeyAppId =>
        new PROPERTYKEY { fmtid = PropertySetId, pid = 5 };
    private static PROPERTYKEY KeyRelaunchCommand =>
        new PROPERTYKEY { fmtid = PropertySetId, pid = 2 };
    private static PROPERTYKEY KeyRelaunchIconResource =>
        new PROPERTYKEY { fmtid = PropertySetId, pid = 3 };
    private static PROPERTYKEY KeyRelaunchDisplayName =>
        new PROPERTYKEY { fmtid = PropertySetId, pid = 4 };

    // The code-drawn fallback icon, kept alive for the process
    // lifetime (Icon.FromHandle does not own its HICON).
    private static Icon? _fallbackIcon;

    // ---- step 5: the startup log ----

    public static void Log(string message)
    {
        try
        {
            string dir = AppPaths.AppDir;
            Directory.CreateDirectory(dir);
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                + " identity: " + message + Environment.NewLine;
            File.AppendAllText(
                Path.Combine(dir, "identity.log"), line);
        }
        catch
        {
            // Logging is best-effort; the terminal must still open.
        }
    }

    // ---- step 1: process AppUserModelID ----

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(
        string appId);

    public static bool SetProcessAppUserModelId()
    {
        try
        {
            int hr = SetCurrentProcessExplicitAppUserModelID(AppId);
            if (hr == 0)
            {
                Log("process-appid: set " + AppId);
                return true;
            }
            Log("process-appid: FAILED hr=0x" + hr.ToString("X8"));
            return false;
        }
        catch (Exception ex)
        {
            Log("process-appid: FAILED " + ex.Message);
            return false;
        }
    }

    // ---- step 2: the icon ----

    /// <summary>
    /// The .ico's bytes from the embedded resource (present when the
    /// build decoded the .b64 first). Null when the build ran without
    /// the decode step — the caller falls back down the chain.
    /// </summary>
    public static byte[]? IconResourceBytes()
    {
        try
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            string? name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(".ico",
                    StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                Log("icon-resource: none embedded (build ran without "
                    + "the .ico decode step)");
                return null;
            }
            using Stream? stream = asm.GetManifestResourceStream(name);
            if (stream == null)
            {
                Log("icon-resource: stream null for " + name);
                return null;
            }
            byte[] bytes = new byte[stream.Length];
            int read = stream.Read(bytes, 0, bytes.Length);
            if (read != bytes.Length)
            {
                Log("icon-resource: short read " + read + "/"
                    + bytes.Length);
                return null;
            }
            Log("icon-resource: " + bytes.Length + " bytes from "
                + name);
            return bytes;
        }
        catch (Exception ex)
        {
            Log("icon-resource: FAILED " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// The materialized .ico file in the app data dir, written from
    /// the embedded bytes when missing or stale. Null when there are
    /// no embedded bytes to materialize from.
    /// </summary>
    public static string? MaterializedIconPath()
    {
        byte[]? bytes = IconResourceBytes();
        if (bytes == null)
            return null;
        try
        {
            string path = Path.Combine(AppPaths.AppDir, IconFileName);
            Directory.CreateDirectory(AppPaths.AppDir);
            bool stale = true;
            if (File.Exists(path))
            {
                try { stale = !File.ReadAllBytes(path).SequenceEqual(bytes); }
                catch { stale = true; }
            }
            if (stale)
            {
                File.WriteAllBytes(path, bytes);
                Log("icon-materialize: wrote " + path + " ("
                    + bytes.Length + " bytes)");
            }
            else
            {
                Log("icon-materialize: up to date " + path);
            }
            return path;
        }
        catch (Exception ex)
        {
            Log("icon-materialize: FAILED " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// The mark drawn in code — the living spec for the .ico, and the
    /// fallback when no .ico file can be loaded. Same design as
    /// assets/make-icon.py: dark ghost tile, ghostly hairline
    /// outline, bright cyan "&gt;_" prompt mark.
    /// </summary>
    public static Bitmap DrawMarkBitmap(int size)
    {
        Bitmap bmp = new Bitmap(size, size,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float u = size / 256f;

            // Tile: rounded rect, near-black wash, ghost hairline.
            using (GraphicsPath tile = RoundedRect(
                8 * u, 8 * u, 240 * u, 240 * u, 40 * u))
            {
                using (var fill = new SolidBrush(Color.FromArgb(13, 18, 24)))
                    g.FillPath(fill, tile);
                using (var outline = new Pen(
                    Color.FromArgb(150, 255, 255, 255),
                    Math.Max(1f, 3 * u)))
                    g.DrawPath(outline, tile);
            }

            // Chevron ">": two thick round-capped strokes.
            using (var pen = new Pen(Color.FromArgb(0, 216, 255),
                Math.Max(2f, 30 * u)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(66 * u, 72 * u),
                    new PointF(130 * u, 128 * u),
                    new PointF(66 * u, 184 * u),
                });
            }

            // Underscore "_": rounded bar at the prompt baseline.
            using (GraphicsPath bar = RoundedRect(
                146 * u, 157 * u, 44 * u, 30 * u, 15 * u))
            {
                using (var fill = new SolidBrush(Color.FromArgb(0, 216, 255)))
                    g.FillPath(fill, bar);
            }
        }
        return bmp;
    }

    private static GraphicsPath RoundedRect(
        float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        float d = r * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// The window icon: embedded .ico, then the materialized file,
    /// then an .ico next to the exe, then the code-drawn mark.
    /// Never returns null — the fallback always draws.
    /// </summary>
    public static Icon GetIcon()
    {
        byte[]? bytes = IconResourceBytes();
        if (bytes != null)
        {
            try
            {
                using (var ms = new MemoryStream(bytes))
                {
                    Icon icon = new Icon(ms);
                    Log("window-icon: embedded .ico (" + icon.Width
                        + "x" + icon.Height + ")");
                    return icon;
                }
            }
            catch (Exception ex)
            {
                Log("window-icon: embedded .ico FAILED " + ex.Message);
            }
        }

        string? path = MaterializedIconPath();
        if (path != null)
        {
            try
            {
                Icon icon = new Icon(path);
                Log("window-icon: materialized file " + path);
                return icon;
            }
            catch (Exception ex)
            {
                Log("window-icon: materialized file FAILED " + ex.Message);
            }
        }

        try
        {
            string nextToExe = Path.Combine(
                AppContext.BaseDirectory, IconFileName);
            if (File.Exists(nextToExe))
            {
                Icon icon = new Icon(nextToExe);
                Log("window-icon: exe-dir file " + nextToExe);
                return icon;
            }
        }
        catch (Exception ex)
        {
            Log("window-icon: exe-dir file FAILED " + ex.Message);
        }

        if (_fallbackIcon == null)
        {
            using (Bitmap bmp = DrawMarkBitmap(256))
            {
                IntPtr hicon = bmp.GetHicon();
                _fallbackIcon = Icon.FromHandle(hicon);
            }
            Log("window-icon: code-drawn fallback mark");
        }
        return _fallbackIcon;
    }

    // ---- step 3: per-window property store ----

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(
        IntPtr hwnd, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("ole32.dll")]
    private static extern void PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(2)] public ushort wReserved1;
        [FieldOffset(4)] public ushort wReserved2;
        [FieldOffset(6)] public ushort wReserved3;
        [FieldOffset(8)] public IntPtr pointer;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint cProps);
        void GetAt(uint iProp, out PROPERTYKEY pkey);
        void GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        void SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        void Commit();
    }

    private static bool SetProp(
        IPropertyStore store, PROPERTYKEY key, string value, string label)
    {
        PROPVARIANT pv = new PROPVARIANT
        {
            vt = VtLpwstr,
            pointer = Marshal.StringToCoTaskMemUni(value),
        };
        try
        {
            store.SetValue(ref key, ref pv);
            Log("window-props: set " + label + " ok");
            return true;
        }
        catch (Exception ex)
        {
            Log("window-props: set " + label + " FAILED " + ex.Message);
            return false;
        }
        finally
        {
            try { PropVariantClear(ref pv); } catch { }
        }
    }

    public static bool SetWindowProperties(
        IntPtr hwnd, string iconResource, string displayName,
        string relaunchCommand)
    {
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out IPropertyStore store);
            if (hr != 0 || store == null)
            {
                Log("window-props: SHGetPropertyStoreForWindow FAILED hr=0x"
                    + hr.ToString("X8"));
                return false;
            }
            bool all = true;
            all &= SetProp(store, KeyAppId, AppId, "id");
            all &= SetProp(store, KeyRelaunchIconResource, iconResource,
                "relaunch-icon");
            all &= SetProp(store, KeyRelaunchDisplayName, displayName,
                "relaunch-name");
            all &= SetProp(store, KeyRelaunchCommand, relaunchCommand,
                "relaunch-command");
            try
            {
                store.Commit();
                Log("window-props: Commit ok");
            }
            catch (Exception ex)
            {
                Log("window-props: Commit FAILED " + ex.Message);
                all = false;
            }
            try { Marshal.ReleaseComObject(store); } catch { }
            Log("window-props: " + (all ? "ALL OK" : "PARTIAL/FAILED"));
            return all;
        }
        catch (Exception ex)
        {
            Log("window-props: FAILED " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Read back the AppUserModelID from a window's property store.
    /// Used by the harness to prove step 3 landed. Null when the
    /// store or the property is missing.
    /// </summary>
    public static string? GetWindowAppId(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
                return null;
            PROPERTYKEY key = KeyAppId;
            store.GetValue(ref key, out PROPVARIANT pv);
            try
            {
                if (pv.vt != VtLpwstr || pv.pointer == IntPtr.Zero)
                    return null;
                return Marshal.PtrToStringUni(pv.pointer);
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    // ---- step 4: Start Menu shortcut (+ shared shortcut helper) ----

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass
    {
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out ushort pwHotkey);
        void SetHotkey(ushort wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        void IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder ppszFileName);
    }

    /// <summary>
    /// The command that relaunches the app: the repo run.bat when it
    /// sits next to the exe's folder, else the exe itself.
    /// </summary>
    public static string ResolveRelaunchCommand()
    {
        try
        {
            string? repoRoot = Directory.GetParent(
                AppContext.BaseDirectory)?.FullName;
            if (repoRoot != null)
            {
                string runBat = Path.Combine(repoRoot, "run.bat");
                if (File.Exists(runBat))
                {
                    Log("relaunch-command: run.bat " + runBat);
                    return runBat;
                }
            }
        }
        catch (Exception ex)
        {
            Log("relaunch-command: run.bat lookup FAILED " + ex.Message);
        }
        string exe = ExePath();
        Log("relaunch-command: exe " + exe);
        return exe;
    }

    public static string ExePath()
    {
        try
        {
            string? path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
                return path;
        }
        catch
        {
        }
        return Path.Combine(AppContext.BaseDirectory,
            "LessRetardedPowershell.exe");
    }

    private static bool CreateShortcut(
        string lnkPath, string target, string workingDir,
        string iconPath, string description)
    {
        IShellLinkW? link = null;
        IPersistFile? file = null;
        IPropertyStore? store = null;
        try
        {
            string? dir = Path.GetDirectoryName(lnkPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            link = (IShellLinkW)new ShellLinkCoClass();
            link.SetPath(target);
            link.SetWorkingDirectory(workingDir);
            link.SetDescription(description);
            link.SetIconLocation(iconPath, 0);
            file = (IPersistFile)link;
            file.Save(lnkPath, false);
            store = (IPropertyStore)link;
            PROPERTYKEY key = KeyAppId;
            PROPVARIANT pv = new PROPVARIANT
            {
                vt = VtLpwstr,
                pointer = Marshal.StringToCoTaskMemUni(AppId),
            };
            try
            {
                store.SetValue(ref key, ref pv);
                store.Commit();
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
            }
            file.Save(lnkPath, false);
            Log("shortcut: created " + lnkPath + " -> " + target);
            return true;
        }
        catch (Exception ex)
        {
            Log("shortcut: FAILED " + lnkPath + " " + ex.Message);
            return false;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
            if (file != null)
            {
                try { Marshal.ReleaseComObject(file); } catch { }
            }
            if (link != null)
            {
                try { Marshal.ReleaseComObject(link); } catch { }
            }
        }
    }

    /// <summary>
    /// Read a shortcut's target path. Null when it cannot be read.
    /// </summary>
    public static string? ReadShortcutTarget(string lnkPath)
    {
        IShellLinkW? link = null;
        IPersistFile? file = null;
        try
        {
            link = (IShellLinkW)new ShellLinkCoClass();
            file = (IPersistFile)link;
            file.Load(lnkPath, 0);
            var sb = new StringBuilder(260);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            string target = sb.ToString();
            return target.Length > 0 ? target : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (file != null)
            {
                try { Marshal.ReleaseComObject(file); } catch { }
            }
            if (link != null)
            {
                try { Marshal.ReleaseComObject(link); } catch { }
            }
        }
    }

    /// <summary>
    /// Read the AppUserModelID stamped in a shortcut's property
    /// store. Null when the shortcut or the property is missing.
    /// </summary>
    public static string? ReadShortcutAppId(string lnkPath)
    {
        IShellLinkW? link = null;
        IPersistFile? file = null;
        IPropertyStore? store = null;
        try
        {
            link = (IShellLinkW)new ShellLinkCoClass();
            file = (IPersistFile)link;
            file.Load(lnkPath, 0);
            store = (IPropertyStore)link;
            PROPERTYKEY key = KeyAppId;
            store.GetValue(ref key, out PROPVARIANT pv);
            try
            {
                if (pv.vt != VtLpwstr || pv.pointer == IntPtr.Zero)
                    return null;
                return Marshal.PtrToStringUni(pv.pointer);
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
            if (file != null)
            {
                try { Marshal.ReleaseComObject(file); } catch { }
            }
            if (link != null)
            {
                try { Marshal.ReleaseComObject(link); } catch { }
            }
        }
    }

    public static string StartMenuShortcutPath()
    {
        string folder = StartMenuFolderOverride ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            "Programs");
        return Path.Combine(folder, ShortcutFileName);
    }

    /// <summary>
    /// Create the Start Menu shortcut, or leave it alone when it
    /// already points at the right target with the right ID stamped.
    /// Runs on every startup (idempotent) — caches get rebuilt and
    /// shortcuts get deleted, and the app re-stamps what it can.
    /// </summary>
    public static bool EnsureStartMenuShortcut()
    {
        try
        {
            string lnk = StartMenuShortcutPath();
            string target = ResolveRelaunchCommand();
            string workingDir = Path.GetDirectoryName(target)
                ?? AppContext.BaseDirectory;
            string? icon = MaterializedIconPath()
                ?? Path.Combine(AppContext.BaseDirectory, IconFileName);
            if (File.Exists(lnk))
            {
                string? curTarget = ReadShortcutTarget(lnk);
                string? curId = ReadShortcutAppId(lnk);
                if (string.Equals(curTarget, target,
                        StringComparison.OrdinalIgnoreCase)
                    && curId == AppId)
                {
                    Log("startmenu-shortcut: exists-ok " + lnk);
                    return true;
                }
                Log("startmenu-shortcut: stale (target=" + curTarget
                    + " id=" + curId + "), recreating");
            }
            return CreateShortcut(lnk, target, workingDir,
                icon ?? target, AppName);
        }
        catch (Exception ex)
        {
            Log("startmenu-shortcut: FAILED " + ex.Message);
            return false;
        }
    }

    // ---- applying it to a window ----

    /// <summary>
    /// Step 2 (window icon) + step 3 (per-window property store)
    /// for a form. Call once the handle exists (OnHandleCreated).
    /// Best-effort; every step logs.
    /// </summary>
    public static void ApplyToWindow(Form form)
    {
        try
        {
            Icon icon = GetIcon();
            form.Icon = icon;
            Log("window-icon: set on form (" + icon.Width + "x"
                + icon.Height + ")");
        }
        catch (Exception ex)
        {
            Log("window-icon: FAILED to set on form " + ex.Message);
        }

        try
        {
            string? iconPath = MaterializedIconPath()
                ?? Path.Combine(AppContext.BaseDirectory, IconFileName);
            string iconResource = iconPath + ",0";
            string relaunch = ResolveRelaunchCommand();
            SetWindowProperties(form.Handle, iconResource, AppName,
                relaunch);
        }
        catch (Exception ex)
        {
            Log("window-props: FAILED " + ex.Message);
        }
    }
}
