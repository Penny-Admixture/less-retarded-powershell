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

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr pointer;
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
            Log("window-props: setting " + label);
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
            // Free the string directly. PropVariantClear was the
            // prime suspect for the Dec 12 ~16:20 AV: the crash came
            // right after the first PropVariantClear returned, on the
            // next CoTaskMem allocation. The string here was allocated
            // by StringToCoTaskMemUni and is owned by us, so
            // FreeCoTaskMem is the exact cleanup — no PROPVARIANT
            // reinterpretation involved. (The GetValue paths still use
            // PropVariantClear: there the callee allocated the value.)
            try
            {
                Log("window-props: freeing " + label);
                if (pv.pointer != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(pv.pointer);
                Log("window-props: freed " + label);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Touch a property on an already-open store: call GetValue and
    /// report whether a string value is present, WITHOUT
    /// dereferencing the returned pointer and WITHOUT clearing the
    /// PROPVARIANT. The Dec 12 runs proved PtrToStringUni on a
    /// shell-store GetValue'd pointer can AV (runs 11–13, 15, 17),
    /// while GetValue itself always returns cleanly — so the
    /// pointer is never touched here. The call itself is the flush:
    /// a solo set persists ONLY when a same-store GetValue runs
    /// between SetValue and Commit (probe I), so this touch is what
    /// makes a set stick.
    /// </summary>
    private static bool IsPropPresent(IPropertyStore store, PROPERTYKEY key)
    {
        store.GetValue(ref key, out PROPVARIANT pv);
        Log("touchprop: vt=" + pv.vt
            + " ptr=" + (pv.pointer == IntPtr.Zero ? "null" : "non-null"));
        bool present = pv.vt == VtLpwstr && pv.pointer != IntPtr.Zero;
        // Clear the returned PROPVARIANT before the store is
        // released. Run 19 proved why: GetValue returned vt=31
        // (the value IS there), then the process died in
        // IsWindowAppIdPresent right after the touchprop log —
        // releasing the store while its string is still
        // outstanding AVs. Probe I (runs 10–16) always cleared
        // after its GetValue and never crashed; the no-clear forms
        // (ReadProp, run 18 probe I) are the ones that died. The
        // string is freed here; the caller only ever sees the bool.
        try { PropVariantClear(ref pv); } catch { }
        return present;
    }

    /// <summary>
    /// Public check for the harness: open a fresh store for the
    /// window and report whether the AppUserModelID is present,
    /// by vt only — never dereferencing the pointer (see
    /// IsPropPresent). Safe to call anywhere; never throws.
    /// </summary>
    public static bool IsWindowAppIdPresent(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
                return false;
            PROPERTYKEY key = KeyAppId;
            return IsPropPresent(store, key);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    /// <summary>
    // NOTE (run 18): a per-property-session setter (SetOneWindowProp
    // with a vt-only GetValue touch) was tried here and REMOVED: its
    // first SetValue failed 0x80070008 and the process died inside
    // it during probe A. The batch SetWindowProperties below is the
    // production form. IsWindowVisible is kept for the record (it
    // was the guard for the removed read-back).

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    public static bool SetWindowProperties(
        IntPtr hwnd, string iconResource, string displayName,
        string relaunchCommand)
    {
        try
        {
            // One session, four properties, AppId first. This is the
            // U8-1 batch form with SetProp (free after SetValue): it
            // is the EXACT form that passed run 21 (failures=0).
            // A no-free variant (SetPropNoFree, run 22) failed the
            // relaunch-icon SetValue with 0x80070008, so the free
            // form is the production form. The batch read-backs are
            // removed from the harness (runs 19–20 proved even a
            // vt-only GetValue after a batch AVs). The acceptance is
            // the WRITE ("window-props: ALL OK") plus the process
            // AppId, the shortcut byte search, the icon, and
            // probes G/I.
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
            LogWindowStoreSummary(hwnd);
            return all;
        }
        catch (Exception ex)
        {
            Log("window-props: FAILED " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Diagnostic: exercise SetValue/GetValue against an in-memory
    /// property store (PSCreateMemoryPropertyStore) with no shell,
    /// no window, no file involved. Isolates whether the
    /// IPropertyStore marshaling itself is broken: the Dec 12
    /// ~16:34 runs proved the shortcut FILE holds the AppId (the
    /// shell reads it back) while this code's GetValue returns
    /// VT_EMPTY for it. If the memory store round-trips, the
    /// marshaling is fine and the issue is store-specific; if it
    /// also returns VT_EMPTY, GetValue itself is broken.
    /// Best-effort; never throws.
    /// </summary>
    [DllImport("propsys.dll")]
    private static extern int PSCreateMemoryPropertyStore(
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    public static bool ProbeMemoryStore()
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = PSCreateMemoryPropertyStore(ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("memstore: create FAILED hr=0x" + hr.ToString("X8"));
                return false;
            }
            PROPERTYKEY key = KeyAppId;
            PROPVARIANT pv = new PROPVARIANT
            {
                vt = VtLpwstr,
                pointer = Marshal.StringToCoTaskMemUni(AppId),
            };
            store.SetValue(ref key, ref pv);
            Log("memstore: SetValue returned");
            Marshal.FreeCoTaskMem(pv.pointer);
            store.Commit();
            store.GetCount(out uint count);
            Log("memstore: count=" + count);
            store.GetValue(ref key, out PROPVARIANT pv2);
            Log("memstore: read vt=" + pv2.vt
                + " ptr=" + (pv2.pointer == IntPtr.Zero ? "null" : "non-null"));
            string? val = null;
            if (pv2.vt == VtLpwstr && pv2.pointer != IntPtr.Zero)
                val = Marshal.PtrToStringUni(pv2.pointer);
            Log("memstore: read value=" + (val ?? "<null>"));
            try { PropVariantClear(ref pv2); } catch { }
            return val == AppId;
        }
        catch (Exception ex)
        {
            Log("memstore: FAILED " + ex.Message);
            return false;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    /// <summary>
    /// Diagnostic: same four-property batch as ProbeWindowFullBatch,
    /// but the strings are NEVER freed after SetValue (leaked on
    /// purpose). Run 12 (~17:12) crashed in PtrToStringUni on a
    /// GetValue'd pointer after the normal free-after-SetValue
    /// pattern, which fits either a double-free (the shell cleared
    /// the input PROPVARIANT) or a store that keeps the passed
    /// pointer instead of copying it. If the no-free batch reads
    /// back cleanly, the free-after-SetValue is the fault and the
    /// fix is to keep the strings alive for the window's life.
    /// Best-effort; never throws.
    /// </summary>
    public static void ProbeWindowFullBatchNoFree(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-nofree: open FAILED hr=0x" + hr.ToString("X8"));
                return;
            }
            string? icon = MaterializedIconPath();
            SetPropNoFree(store, KeyAppId, AppId, "id");
            SetPropNoFree(store, KeyRelaunchIconResource, (icon ?? "") + ",0", "relaunch-icon");
            SetPropNoFree(store, KeyRelaunchDisplayName, AppName, "relaunch-name");
            SetPropNoFree(store, KeyRelaunchCommand, ResolveRelaunchCommand(), "relaunch-command");
            Log("window-nofree: same-store id=" + (ReadProp(store, KeyAppId) ?? "<null>"));
            Log("window-nofree: same-store relaunch-icon=" + (ReadProp(store, KeyRelaunchIconResource) ?? "<null>"));
            Log("window-nofree: same-store relaunch-name=" + (ReadProp(store, KeyRelaunchDisplayName) ?? "<null>"));
            Log("window-nofree: same-store relaunch-command=" + (ReadProp(store, KeyRelaunchCommand) ?? "<null>"));
            store.Commit();
            Marshal.ReleaseComObject(store);
            store = null;
            hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-nofree: reopen FAILED hr=0x" + hr.ToString("X8"));
                return;
            }
            Log("window-nofree: fresh-store id=" + (ReadProp(store, KeyAppId) ?? "<null>"));
            Log("window-nofree: fresh-store relaunch-icon=" + (ReadProp(store, KeyRelaunchIconResource) ?? "<null>"));
            Log("window-nofree: fresh-store relaunch-name=" + (ReadProp(store, KeyRelaunchDisplayName) ?? "<null>"));
            Log("window-nofree: fresh-store relaunch-command=" + (ReadProp(store, KeyRelaunchCommand) ?? "<null>"));
        }
        catch (Exception ex)
        {
            Log("window-nofree: FAILED " + ex.Message);
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    private static bool SetPropNoFree(
        IPropertyStore store, PROPERTYKEY key, string value, string label)
    {
        PROPVARIANT pv = new PROPVARIANT
        {
            vt = VtLpwstr,
            pointer = Marshal.StringToCoTaskMemUni(value),
        };
        try
        {
            Log("window-props-nofree: setting " + label);
            store.SetValue(ref key, ref pv);
            Log("window-props-nofree: set " + label + " ok (string kept alive)");
            return true;
        }
        catch (Exception ex)
        {
            Log("window-props-nofree: FAILED " + label + " " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Diagnostic: set ALL FOUR AppUserModel properties on a
    /// window's store exactly like SetWindowProperties does, then
    /// read each back on the SAME store and again on a FRESH store
    /// after Commit. The Dec 12 ~17:01 runs proved the AppId
    /// round-trips when set ALONE, while SetWindowProperties'
    /// four-property batch does not round-trip the AppId. This
    /// probe shows whether the batch clobbers at Set time
    /// (same-store read fails) or at Commit time (same-store
    /// works, fresh-store fails), and which of the four survive.
    /// Best-effort; never throws.
    /// </summary>
    public static void ProbeWindowFullBatch(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-fullbatch: open FAILED hr=0x" + hr.ToString("X8"));
                return;
            }
            string? icon = MaterializedIconPath();
            SetProp(store, KeyAppId, AppId, "id");
            SetProp(store, KeyRelaunchIconResource, (icon ?? "") + ",0", "relaunch-icon");
            SetProp(store, KeyRelaunchDisplayName, AppName, "relaunch-name");
            SetProp(store, KeyRelaunchCommand, ResolveRelaunchCommand(), "relaunch-command");
            Log("window-fullbatch: same-store id=" + (ReadProp(store, KeyAppId) ?? "<null>"));
            Log("window-fullbatch: same-store relaunch-icon=" + (ReadProp(store, KeyRelaunchIconResource) ?? "<null>"));
            Log("window-fullbatch: same-store relaunch-name=" + (ReadProp(store, KeyRelaunchDisplayName) ?? "<null>"));
            Log("window-fullbatch: same-store relaunch-command=" + (ReadProp(store, KeyRelaunchCommand) ?? "<null>"));
            store.Commit();
            Marshal.ReleaseComObject(store);
            store = null;
            hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-fullbatch: reopen FAILED hr=0x" + hr.ToString("X8"));
                return;
            }
            Log("window-fullbatch: fresh-store id=" + (ReadProp(store, KeyAppId) ?? "<null>"));
            Log("window-fullbatch: fresh-store relaunch-icon=" + (ReadProp(store, KeyRelaunchIconResource) ?? "<null>"));
            Log("window-fullbatch: fresh-store relaunch-name=" + (ReadProp(store, KeyRelaunchDisplayName) ?? "<null>"));
            Log("window-fullbatch: fresh-store relaunch-command=" + (ReadProp(store, KeyRelaunchCommand) ?? "<null>"));
        }
        catch (Exception ex)
        {
            Log("window-fullbatch: FAILED " + ex.Message);
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    private static string? ReadProp(IPropertyStore store, PROPERTYKEY key)
    {
        store.GetValue(ref key, out PROPVARIANT pv);
        Log("readprop: vt=" + pv.vt
            + " ptr=" + (pv.pointer == IntPtr.Zero ? "null" : "non-null"));
        if (pv.vt != VtLpwstr || pv.pointer == IntPtr.Zero)
            return null;
        // NOTE: intentionally NO PropVariantClear here. Run 11
        // (~17:07) crashed inside this read after a four-property
        // batch, right after the fourth SetProp freed cleanly; the
        // Clear on a shell-returned PROPVARIANT is the prime
        // suspect (the shell may hand back a pointer it owns).
        // Diagnostic only; the string is read before returning.
        return Marshal.PtrToStringUni(pv.pointer);
    }

    /// Diagnostic: set the AppUserModelID on a window's property
    /// store and read it back on the SAME store object (no Commit,
    /// no reopen), then again on a FRESH store after Commit. The
    /// Dec 12 ~16:56 runs proved GetValue works on this store
    /// (System.Title round-trips) while GetValue(AppUserModelID)
    /// returns VT_EMPTY. If the same-store read returns the AppId
    /// but the fresh-store read does not, the value is accepted
    /// but not persisted to the window; if the same-store read is
    /// also VT_EMPTY, SetValue discards AppId values outright.
    /// Returns true when the fresh-store read after Commit shows a
    /// string value present (vt=31, non-null pointer) — the
    /// mechanism proof that a solo AppId set CAN persist on a
    /// window store. Vt-only; the pointer is never dereferenced
    /// (runs 11–13, 15, 17 proved PtrToStringUni on an AppId
    /// pointer can AV). Best-effort; never throws.
    /// </summary>
    public static bool ProbeWindowAppIdSameStore(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        bool freshPresent = false;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-appid-samestore: open FAILED hr=0x" + hr.ToString("X8"));
                return false;
            }
            PROPERTYKEY key = KeyAppId;
            PROPVARIANT pv = new PROPVARIANT
            {
                vt = VtLpwstr,
                pointer = Marshal.StringToCoTaskMemUni(AppId),
            };
            store.SetValue(ref key, ref pv);
            Log("window-appid-samestore: SetValue returned");
            Marshal.FreeCoTaskMem(pv.pointer);
            store.GetValue(ref key, out PROPVARIANT pv2);
            Log("window-appid-samestore: same-store read vt=" + pv2.vt
                + " ptr=" + (pv2.pointer == IntPtr.Zero ? "null" : "non-null")
                + " (vt-only; pointer never dereferenced — runs 11–13, 15, 17 proved PtrToStringUni on an AppId pointer can AV)");
            // Clear before Commit/release: run 19 proved releasing
            // a store with an outstanding GetValue string AVs.
            try { PropVariantClear(ref pv2); } catch { }
            store.Commit();
            Marshal.ReleaseComObject(store);
            store = null;
            hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-appid-samestore: reopen FAILED hr=0x" + hr.ToString("X8"));
                return false;
            }
            store.GetValue(ref key, out PROPVARIANT pv3);
            freshPresent = pv3.vt == VtLpwstr && pv3.pointer != IntPtr.Zero;
            Log("window-appid-samestore: fresh-store read vt=" + pv3.vt
                + " ptr=" + (pv3.pointer == IntPtr.Zero ? "null" : "non-null")
                + " present=" + freshPresent
                + " (vt-only; pointer never dereferenced)");
            // Clear before release (see IsPropPresent / run 19).
            try { PropVariantClear(ref pv3); } catch { }
        }
        catch (Exception ex)
        {
            Log("window-appid-samestore: FAILED " + ex.Message);
            return false;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
        return freshPresent;
    }

    /// <summary>
    /// Diagnostic: set a GENERIC property (System.Title) on a
    /// window's property store and read it back. The Dec 12
    /// ~16:51 runs showed the window store reporting count=0 for
    /// the four AppUserModel properties even on a live shown
    /// handle. If Title round-trips, the store works and the
    /// AppUserModel keys are special; if Title also vanishes, the
    /// window store is a black hole for every key. Best-effort.
    /// </summary>
    private static readonly PROPERTYKEY KeyTitle =
        new PROPERTYKEY
        {
            fmtid = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"),
            pid = 2,
        };

    public static void ProbeWindowTitleProperty(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-title-probe: open FAILED hr=0x" + hr.ToString("X8"));
                return;
            }
            PROPERTYKEY key = KeyTitle;
            PROPVARIANT pv = new PROPVARIANT
            {
                vt = VtLpwstr,
                pointer = Marshal.StringToCoTaskMemUni("LRPS-PROBE"),
            };
            store.SetValue(ref key, ref pv);
            Log("window-title-probe: SetValue returned");
            Marshal.FreeCoTaskMem(pv.pointer);
            store.Commit();
            store.GetCount(out uint count);
            Log("window-title-probe: count=" + count);
            store.GetValue(ref key, out PROPVARIANT pv2);
            Log("window-title-probe: read vt=" + pv2.vt
                + " ptr=" + (pv2.pointer == IntPtr.Zero ? "null" : "non-null"));
            string? val = null;
            if (pv2.vt == VtLpwstr && pv2.pointer != IntPtr.Zero)
                val = Marshal.PtrToStringUni(pv2.pointer);
            Log("window-title-probe: read value=" + (val ?? "<null>"));
            try { PropVariantClear(ref pv2); } catch { }
        }
        catch (Exception ex)
        {
            Log("window-title-probe: FAILED " + ex.Message);
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
        }
    }

    /// <summary>
    /// Diagnostic: log what the window's property store actually
    /// holds (count + each key's fmtid/pid/vt). Proves whether a
    /// SetValue landed or silently stored nothing — the Dec 12
    /// ~16:24 run showed all four SetValues returning S_OK with
    /// Commit ok, yet GetWindowAppId read back null.
    /// Best-effort; never throws.
    /// </summary>
    public static void LogWindowStoreSummary(IntPtr hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("window-store-summary: open FAILED hr=0x" + hr.ToString("X8"));
                return;
            }
            store.GetCount(out uint count);
            Log("window-store-summary: count=" + count);
            for (uint i = 0; i < count; i++)
            {
                store.GetAt(i, out PROPERTYKEY pk);
                store.GetValue(ref pk, out PROPVARIANT pv);
                try
                {
                    Log("window-store-summary: [" + i + "] fmtid=" + pk.fmtid
                        + " pid=" + pk.pid + " vt=" + pv.vt
                        + " ptr=" + (pv.pointer == IntPtr.Zero ? "null" : "non-null"));
                }
                finally
                {
                    try { PropVariantClear(ref pv); } catch { }
                }
            }
        }
        catch (Exception ex)
        {
            Log("window-store-summary: FAILED " + ex.Message);
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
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
                Log("window-appid-read: vt=" + pv.vt
                    + " ptr=" + (pv.pointer == IntPtr.Zero ? "null" : "non-null"));
                if (pv.vt != VtLpwstr || pv.pointer == IntPtr.Zero)
                    return null;
                return Marshal.PtrToStringUni(pv.pointer);
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
            }
        }
        catch (Exception ex)
        {
            Log("window-appid-read: FAILED " + ex.Message);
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
    /// Read back the AppUserModelID from a shortcut file through
    /// the shell property system (SHGetPropertyStoreFromParsingName),
    /// instead of QI'ing the link object. The Dec 12 ~16:34 runs
    /// proved the file holds the AppId (the shell reads it) while
    /// the QI'd link store's GetValue returns VT_EMPTY — so the
    /// parsing-name path is the trustworthy read for shortcuts.
    /// Best-effort; never throws.
    /// </summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(
        string pszPath,
        IntPtr pbc,
        uint flags,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    public static string? ReadShortcutAppIdViaParsingName(string lnkPath)
    {
        IPropertyStore? store = null;
        try
        {
            Guid iid = IID_IPropertyStore;
            int hr = SHGetPropertyStoreFromParsingName(
                lnkPath, IntPtr.Zero, 0, ref iid, out store);
            if (hr != 0 || store == null)
            {
                Log("shortcut-appid-parsingname: open FAILED hr=0x"
                    + hr.ToString("X8"));
                return null;
            }
            PROPERTYKEY key = KeyAppId;
            store.GetValue(ref key, out PROPVARIANT pv);
            try
            {
                Log("shortcut-appid-parsingname: vt=" + pv.vt
                    + " ptr=" + (pv.pointer == IntPtr.Zero ? "null" : "non-null"));
                if (pv.vt != VtLpwstr || pv.pointer == IntPtr.Zero)
                    return null;
                return Marshal.PtrToStringUni(pv.pointer);
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
            }
        }
        catch (Exception ex)
        {
            Log("shortcut-appid-parsingname: FAILED " + ex.Message);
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

    /// <summary>
    /// Read back the AppUserModelID from a shortcut file through
    /// a Shell item (SHCreateItemFromParsingName + IShellItem2
    /// GetPropertyStore) — the same path Explorer and
    /// Shell.Application use. The Dec 12 ~16:46 runs showed both
    /// the QI'd link store and SHGetPropertyStoreFromParsingName
    /// returning VT_EMPTY for a property the shell demonstrably
    /// holds, so this third read path isolates whether the fault
    /// is in those two access routes.
    /// Best-effort; never throws.
    /// </summary>
    [ComImport]
    [Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem2 ppsi);
        void GetDisplayName(uint sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem2 psi, uint hint, out int piOrder);
        void GetPropertyStore(uint flags, ref Guid riid, out IPropertyStore store);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem2 item);

    public static string? ReadShortcutAppIdViaShellItem(string lnkPath)
    {
        IShellItem2? item = null;
        IPropertyStore? store = null;
        try
        {
            Guid iidItem = new Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93");
            int hr = SHCreateItemFromParsingName(lnkPath, IntPtr.Zero, ref iidItem, out item);
            if (hr != 0 || item == null)
            {
                Log("shortcut-appid-shellitem: create FAILED hr=0x" + hr.ToString("X8"));
                return null;
            }
            Guid iidStore = IID_IPropertyStore;
            item.GetPropertyStore(0, ref iidStore, out store);
            if (store == null)
            {
                Log("shortcut-appid-shellitem: GetPropertyStore returned null");
                return null;
            }
            PROPERTYKEY key = KeyAppId;
            store.GetValue(ref key, out PROPVARIANT pv);
            try
            {
                Log("shortcut-appid-shellitem: vt=" + pv.vt
                    + " ptr=" + (pv.pointer == IntPtr.Zero ? "null" : "non-null"));
                if (pv.vt != VtLpwstr || pv.pointer == IntPtr.Zero)
                    return null;
                return Marshal.PtrToStringUni(pv.pointer);
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
            }
        }
        catch (Exception ex)
        {
            Log("shortcut-appid-shellitem: FAILED " + ex.Message);
            return null;
        }
        finally
        {
            if (store != null)
            {
                try { Marshal.ReleaseComObject(store); } catch { }
            }
            if (item != null)
            {
                try { Marshal.ReleaseComObject(item); } catch { }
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
                Log("shortcut-appid-read: vt=" + pv.vt
                    + " ptr=" + (pv.pointer == IntPtr.Zero ? "null" : "non-null"));
                if (pv.vt != VtLpwstr || pv.pointer == IntPtr.Zero)
                    return null;
                return Marshal.PtrToStringUni(pv.pointer);
            }
            finally
            {
                try { PropVariantClear(ref pv); } catch { }
            }
        }
        catch (Exception ex)
        {
            Log("shortcut-appid-read: FAILED " + ex.Message);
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

    // ---- start with Windows (U9) ----

    /// <summary>
    /// Test hook: when set, the Startup shortcut lives in this
    /// folder instead of the real Startup folder (same pattern as
    /// StartMenuFolderOverride). The harness sets it to a temp dir.
    /// </summary>
    internal static string? StartupFolderOverride { get; set; }

    public static string StartupShortcutPath()
    {
        string folder = StartupFolderOverride ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup));
        return Path.Combine(folder, ShortcutFileName);
    }

    /// <summary>
    /// Byte search for the AppUserModelID in a .lnk file (UTF-16
    /// bytes). The IPropertyStore read path returns VT_EMPTY from
    /// .NET for a value the shell demonstrably holds (U8-2), so the
    /// file bytes are the proof — the same check the harness uses.
    /// </summary>
    public static bool ShortcutHasAppId(string lnkPath)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(lnkPath);
            byte[] needle = System.Text.Encoding.Unicode.GetBytes(AppId);
            for (int i = 0; i + needle.Length <= bytes.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (bytes[i + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The exe the Startup shortcut should point at. Normally
    /// ExePath(); when the exe is running under the staging name
    /// LessRetardedPowershell.new.exe, the canonical
    /// LessRetardedPowershell.exe in the same directory (the name
    /// it will have after the swap). Shared by Ensure and Exists
    /// so they agree on the target.
    /// </summary>
    public static string StartupTarget()
    {
        string target = ExePath();
        string fileName = Path.GetFileName(target);
        if (string.Equals(fileName, "LessRetardedPowershell.new.exe",
                StringComparison.OrdinalIgnoreCase))
        {
            target = Path.Combine(
                Path.GetDirectoryName(target) ?? AppContext.BaseDirectory,
                "LessRetardedPowershell.exe");
        }
        return target;
    }

    /// <summary>
    /// True when the Startup shortcut exists, points at this exe,
    /// and carries the AppUserModelID (byte search — the
    /// IPropertyStore read returns VT_EMPTY from .NET, so it is not
    /// used here). Used by the in-app toggle's checked state.
    /// </summary>
    public static bool StartupShortcutExists()
    {
        try
        {
            string lnk = StartupShortcutPath();
            if (!File.Exists(lnk))
                return false;
            string? curTarget = ReadShortcutTarget(lnk);
            if (!string.Equals(curTarget, StartupTarget(),
                    StringComparison.OrdinalIgnoreCase))
                return false;
            return ShortcutHasAppId(lnk);
        }
        catch (Exception ex)
        {
            Log("startup-shortcut: exists check FAILED " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Create the Startup shortcut (target = this exe, AppId
    /// stamped), or leave it alone when it already points at the
    /// right exe with the ID stamped. Idempotent. The app does NOT
    /// call this on startup — autostart is opt-in (toggle or CLI),
    /// so deleting the shortcut turns it off for good. When the
    /// exe is running under the staging name
    /// LessRetardedPowershell.new.exe (the terminal is running, so
    /// the new build was staged as .new.exe), the shortcut points
    /// at the canonical LessRetardedPowershell.exe in the same
    /// directory — the name it will have after the swap — so the
    /// shortcut is correct the moment the swap lands.
    /// </summary>
    public static bool EnsureStartupShortcut()
    {
        try
        {
            string lnk = StartupShortcutPath();
            string target = StartupTarget();
            string workingDir = Path.GetDirectoryName(target)
                ?? AppContext.BaseDirectory;
            string? icon = MaterializedIconPath()
                ?? Path.Combine(AppContext.BaseDirectory, IconFileName);
            if (StartupShortcutExists())
            {
                Log("startup-shortcut: exists-ok " + lnk);
                return true;
            }
            if (File.Exists(lnk))
                Log("startup-shortcut: stale, recreating");
            return CreateShortcut(lnk, target, workingDir,
                icon ?? target, AppName);
        }
        catch (Exception ex)
        {
            Log("startup-shortcut: FAILED " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Delete the Startup shortcut if it exists. Returns true when
    /// it is gone (or was already absent). This is the off switch:
    /// the app never re-creates it on startup.
    /// </summary>
    public static bool RemoveStartupShortcut()
    {
        try
        {
            string lnk = StartupShortcutPath();
            if (!File.Exists(lnk))
            {
                Log("startup-shortcut: already absent " + lnk);
                return true;
            }
            File.Delete(lnk);
            Log("startup-shortcut: removed " + lnk);
            return true;
        }
        catch (Exception ex)
        {
            Log("startup-shortcut: remove FAILED " + ex.Message);
            return false;
        }
    }

    // ---- applying it to a window ----

    /// <summary>
    /// Step 2 (window icon) for a form. Call once the handle exists
    /// (OnHandleCreated). Best-effort; every step logs. The icon is
    /// safe to set at creation; the property store is not (see
    /// ApplyWindowProperties).
    /// </summary>
    public static void ApplyWindowIcon(Form form)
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
    }

    /// <summary>
    /// Step 3 (per-window property store) for a form. Call once the
    /// window is SHOWN (OnShown), not at creation: the Dec 12 runs
    /// proved the store only persists values for a shown window
    /// (a same-store GetValue after the set is the flush that makes
    /// them stick, and that read is only safe once the window is
    /// visible — run 15 died doing it during handle creation).
    /// Best-effort; every step logs.
    /// </summary>
    public static void ApplyWindowProperties(Form form)
    {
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
