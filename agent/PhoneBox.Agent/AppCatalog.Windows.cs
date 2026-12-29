using System.Runtime.InteropServices;
using System.Diagnostics;

namespace PhoneBox.Agent;

internal sealed record WindowsShellApp(string Name, string AppUserModelId);

internal interface IWindowsAppsShell
{
    IReadOnlyList<WindowsShellApp> Discover();
    byte[]? Icon(string appUserModelId);
    bool Launch(string appUserModelId);
}

internal static class WindowsAppCatalog
{
    internal const string AppsFolderPrefix = @"shell:AppsFolder\";
    internal const string AppsFolderNamespacePrefix = @"::{4234D49B-0245-4DF3-B780-3893943456E1}\";
    internal const string AppsFolderShellNamespacePrefix = @"shell:::{4234D49B-0245-4DF3-B780-3893943456E1}\";

    internal static IReadOnlyList<WindowsShellApp> Normalize(IEnumerable<WindowsShellApp> apps)
    {
        var found = new Dictionary<string, WindowsShellApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            if (string.IsNullOrWhiteSpace(app.Name) || string.IsNullOrWhiteSpace(app.AppUserModelId)) continue;
            var identity = app.AppUserModelId.Trim();
            if (!ValidIdentity(identity)) continue;
            found.TryAdd(identity, new WindowsShellApp(app.Name.Trim(), identity));
        }
        return found.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static bool ValidIdentity(string? identity)
    {
        if (string.IsNullOrWhiteSpace(identity)) return false;
        identity = identity.Trim();
        return identity.Length <= 512
            && identity.IndexOf('\0') < 0
            && !identity.Contains('\r')
            && !identity.Contains('\n')
            && !identity.Contains('/')
            && ValidSeparators(identity);
    }

    private static bool ValidSeparators(string identity)
    {
        if (identity.Contains('\\'))
        {
            var drivePath = identity.Length >= 3
                && char.IsLetter(identity[0]) && identity[1] == ':' && identity[2] == '\\';
            var uncPath = identity.StartsWith(@"\\", StringComparison.Ordinal);
            var guidShellPath = identity.Length > 39
                && identity[0] == '{'
                && identity[38] == '\\'
                && Guid.TryParse(identity[..38], out _);
            if (!drivePath && !uncPath && !guidShellPath) return false;
        }
        if (identity.Contains(':'))
            return identity.Length >= 3
                && char.IsLetter(identity[0]) && identity[1] == ':' && identity[2] == '\\';
        return true;
    }

    internal static string? IdentityFromParsingName(string? parsingName)
    {
        if (string.IsNullOrWhiteSpace(parsingName)) return null;
        // AppsFolder parsing names are launch identities, not necessarily PKEY_AppUserModel_ID text.
        // Only recognized AppsFolder forms are accepted; the Windows runtime must validate which suffixes are launchable.
        string? identity = null;
        if (parsingName.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
            identity = parsingName[AppsFolderPrefix.Length..];
        else if (parsingName.StartsWith(AppsFolderShellNamespacePrefix, StringComparison.OrdinalIgnoreCase))
            identity = parsingName[AppsFolderShellNamespacePrefix.Length..];
        else if (parsingName.StartsWith(AppsFolderNamespacePrefix, StringComparison.OrdinalIgnoreCase))
            identity = parsingName[AppsFolderNamespacePrefix.Length..];
        else
            identity = parsingName;
        identity = identity?.Trim();
        return ValidIdentity(identity) ? identity : null;
    }

    internal static bool TryLaunch(IWindowsAppsShell shell, IEnumerable<WindowsShellApp> apps, string id)
    {
        var app = Normalize(apps).FirstOrDefault(a =>
            string.Equals(AppCatalog.IdOf("windows:" + a.AppUserModelId), id, StringComparison.OrdinalIgnoreCase));
        return app is not null && shell.Launch(app.AppUserModelId);
    }
}

public sealed partial class AppCatalog
{
    internal IWindowsAppsShell? WindowsShell { get; init; }

#if WINDOWS
    private IEnumerable<WindowsShellApp> ReadWindowsApps(IWindowsAppsShell? shell) =>
        (shell ?? WindowsAppsShell.Instance).Discover();

    private byte[]? WindowsIcon(AppEntry app, bool media)
    {
        try { return (WindowsShell ?? (media ? WindowsAppsShell.Media : WindowsAppsShell.Instance)).Icon(app.Path); }
        catch (TimeoutException)
        {
            LogDiscoveryFailure("icon_timeout");
            return null;
        }
        catch
        {
            LogDiscoveryFailure("icon");
            return null;
        }
    }

    private bool LaunchWindowsApp(string appUserModelId, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;
        return (WindowsShell ?? WindowsAppsShell.Instance).Launch(appUserModelId);
    }
#else
    private IEnumerable<WindowsShellApp> ReadWindowsApps(IWindowsAppsShell? shell) => [];
    private byte[]? WindowsIcon(AppEntry app, bool media) => null;
    private bool LaunchWindowsApp(string appUserModelId, CancellationToken ct) => false;
#endif
}

#if WINDOWS
internal sealed class WindowsAppsShell(StaWorker worker) : IWindowsAppsShell
{
    internal static readonly WindowsAppsShell Instance = new(StaWorker.Catalog);
    internal static readonly WindowsAppsShell Media = new(StaWorker.Media);

    public IReadOnlyList<WindowsShellApp> Discover() =>
        StaInvoke(() => EnumerateApps()) as IReadOnlyList<WindowsShellApp> ?? [];

    public byte[]? Icon(string appUserModelId)
    {
        if (!ValidIdentity(appUserModelId)) return null;
        return StaInvoke(() => ReadIcon(appUserModelId)) as byte[];
    }

    public bool Launch(string appUserModelId)
    {
        if (!ValidIdentity(appUserModelId)) return false;
        try
        {
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false, WorkingDirectory = AppPaths.NeutralCwd };
            psi.ArgumentList.Add(@"shell:AppsFolder\" + appUserModelId);
            using var process = System.Diagnostics.Process.Start(psi);
            return process is not null;
        }
        catch { return false; }
    }

    internal static bool ValidIdentity(string? identity) => WindowsAppCatalog.ValidIdentity(identity);

    private object StaInvoke(Func<object?> action)
    {
        return worker.Invoke(() =>
        {
            bool initialized = false;
            try
            {
                var hr = Ole32.CoInitializeEx(IntPtr.Zero, Ole32.COINIT_APARTMENTTHREADED);
                if (hr is not 0 and not 1) throw new COMException("CoInitializeEx failed", hr);
                initialized = true;
                return action();
            }
            finally
            {
                if (initialized) Ole32.CoUninitialize();
            }
        }, 10_000);
    }

    private static IReadOnlyList<WindowsShellApp> EnumerateApps()
    {
        nint desktop = 0, appsPidl = 0, appsFolder = 0, item = 0;
        IShellFolder? desktopFolder = null;
        IShellFolder? folder = null;
        IEnumIDList? e = null;
        try
        {
            var parseHr = Shell32.SHParseDisplayName(@"shell:AppsFolder", 0, out appsPidl, 0, out _);
            if (parseHr < 0 || appsPidl == 0)
                throw new COMException("AppsFolder parsing failed", parseHr);
            var desktopHr = Shell32.SHGetDesktopFolder(out desktop);
            if (desktopHr < 0 || desktop == 0)
                throw new COMException("Desktop folder unavailable", desktopHr);
            var desktopPointer = desktop;
            desktop = 0;
            try { desktopFolder = (IShellFolder)Marshal.GetObjectForIUnknown(desktopPointer); }
            finally { if (desktopPointer != 0) Marshal.Release(desktopPointer); }
            var shellFolderIid = typeof(IShellFolder).GUID;
            var bindHr = desktopFolder.BindToObject(appsPidl, 0, ref shellFolderIid, out appsFolder);
            if (bindHr < 0 || appsFolder == 0)
                throw new COMException("AppsFolder binding failed", bindHr);
            var appsFolderPointer = appsFolder;
            appsFolder = 0;
            try { folder = (IShellFolder)Marshal.GetObjectForIUnknown(appsFolderPointer); }
            finally { if (appsFolderPointer != 0) Marshal.Release(appsFolderPointer); }
            var enumHr = folder.EnumObjects(0, SHCONTF_FOLDERS | SHCONTF_NONFOLDERS, out e);
            if (enumHr < 0 || e is null)
                throw new COMException("AppsFolder enumeration unavailable", enumHr);

            var found = new Dictionary<string, WindowsShellApp>(StringComparer.OrdinalIgnoreCase);
            nint[] pidl = new nint[1];
            var count = 0;
            int nextHr;
            while (true)
            {
                nextHr = e.Next(1, pidl, out var fetched);
                if (nextHr == 1) break;
                if (nextHr != 0) throw new COMException("AppsFolder enumeration incomplete", nextHr);
                if (fetched != 1) throw new COMException("AppsFolder enumeration incomplete");
                count++;
                nint combined = 0;
                item = 0;
                try
                {
                    combined = Shell32.ILCombine(appsPidl, pidl[0]);
                    if (combined == 0)
                        throw new COMException("AppsFolder item combination failed");
                    var itemIid = typeof(IShellItem).GUID;
                    var childHr = Shell32.SHCreateItemFromIDList(combined, ref itemIid, out item);
                    if (childHr < 0 || item == 0)
                        throw new COMException("AppsFolder item creation failed", childHr);
                    var itemPointer = item;
                    item = 0;
                    IShellItem shellItem;
                    try { shellItem = (IShellItem)Marshal.GetObjectForIUnknown(itemPointer); }
                    finally { if (itemPointer != 0) Marshal.Release(itemPointer); }
                    try
                    {
                        var name = DisplayName(shellItem);
                        var identity = AppUserModelId(shellItem) ?? ParsingIdentity(shellItem);
                        if (!string.IsNullOrWhiteSpace(name) && WindowsAppCatalog.ValidIdentity(identity))
                            found.TryAdd(identity!.Trim(), new WindowsShellApp(name.Trim(), identity.Trim()));
                    }
                    finally { Marshal.ReleaseComObject(shellItem); }
                }
                finally
                {
                    if (combined != 0) Marshal.FreeCoTaskMem(combined);
                    if (pidl[0] != 0) Marshal.FreeCoTaskMem(pidl[0]);
                    pidl[0] = 0;
                }
            }
            return found.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        finally
        {
            if (e is not null) Marshal.ReleaseComObject(e);
            if (folder is not null) Marshal.ReleaseComObject(folder);
            if (desktopFolder is not null) Marshal.ReleaseComObject(desktopFolder);
            if (desktop != 0) Marshal.Release(desktop);
            if (appsPidl != 0) Marshal.FreeCoTaskMem(appsPidl);
            if (appsFolder != 0) Marshal.Release(appsFolder);
            if (item != 0) Marshal.Release(item);
        }
    }

    private static string? DisplayName(IShellItem item)
    {
        if (item.GetDisplayName(SIGDN_NORMALDISPLAY, out var ptr) < 0 || ptr == 0) return null;
        try { return Marshal.PtrToStringUni(ptr); } finally { Marshal.FreeCoTaskMem(ptr); }
    }

    private static string? ParsingIdentity(IShellItem item)
    {
        if (item.GetDisplayName(SIGDN_DESKTOPABSOLUTEPARSING, out var ptr) < 0 || ptr == 0) return null;
        string? parsing;
        try { parsing = Marshal.PtrToStringUni(ptr); } finally { Marshal.FreeCoTaskMem(ptr); }
        return WindowsAppCatalog.IdentityFromParsingName(parsing);
    }

    private static string? AppUserModelId(IShellItem item)
    {
        try
        {
            // The cast shares the caller's shell item RCW. Only the caller releases it.
            var store = (IPropertyStore)item;
            var key = new PROPERTYKEY(
                new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
            if (store.GetValue(ref key, out var value) < 0)
                return null;
            try
            {
                if (value.vt != 31 || value.pointer == 0)
                    return null;
                return Marshal.PtrToStringUni(value.pointer);
            }
            finally { Ole32.PropVariantClear(ref value); }
        }
        catch { return null; }
    }

    private static byte[]? ReadIcon(string appUserModelId)
    {
        nint factoryPtr = 0;
        IShellItemImageFactory? factory = null;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            var hr = Shell32.SHCreateItemFromParsingName(WindowsAppCatalog.AppsFolderPrefix + appUserModelId, 0, ref iid, out factoryPtr);
            if (hr < 0 || factoryPtr == 0) return null;
            var pointer = factoryPtr;
            factoryPtr = 0;
            try { factory = (IShellItemImageFactory)Marshal.GetObjectForIUnknown(pointer); }
            finally { if (pointer != 0) Marshal.Release(pointer); }
            hr = factory.GetImage(new SIZE { cx = 96, cy = 96 }, SIIGBF_ICONONLY, out var bitmap);
            if (hr < 0 || bitmap == 0) return null;
            try { return WindowsBitmap.BitmapToPng(bitmap); }
            finally { Gdi32.DeleteObject(bitmap); }
        }
        finally
        {
            if (factory is not null) Marshal.ReleaseComObject(factory);
            if (factoryPtr != 0) Marshal.Release(factoryPtr);
        }
    }

    private const uint SHCONTF_FOLDERS = 0x20;
    private const uint SHCONTF_NONFOLDERS = 0x40;
    private const uint SIGDN_NORMALDISPLAY = 0;
    private const uint SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;
    private const uint SIIGBF_ICONONLY = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(nint hwnd, nint pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName,
            ref uint pchEaten, out nint ppidl, ref uint pdwAttributes);
        [PreserveSig] int EnumObjects(nint hwnd, uint grfFlags, [MarshalAs(UnmanagedType.Interface)] out IEnumIDList ppenum);
        [PreserveSig] int BindToObject(nint pidl, nint pbc, ref Guid riid, out nint ppv);
        [PreserveSig] int BindToStorage(nint pidl, nint pbc, ref Guid riid, out nint ppv);
        [PreserveSig] int CreateViewObject(nint hwnd, ref Guid riid, out nint ppv);
        [PreserveSig] int GetAttributesOf(uint cidl, nint[] apidl, ref uint rgfInOut);
        [PreserveSig] int GetUIObjectOf(nint hwnd, uint cidl, nint[] apidl, ref Guid riid, nint reserved, out nint ppv);
        [PreserveSig] int GetDisplayNameOf(nint pidl, uint uFlags, out nint name);
        [PreserveSig] int SetNameOf(nint hwnd, nint pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint uFlags, out nint ppidlOut);
    }

    [ComImport, Guid("000214F2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumIDList
    {
        [PreserveSig] int Next(uint celt, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] nint[] rgelt, out uint pceltFetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumIDList ppenum);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint pbc, ref Guid bhid, ref Guid riid, out nint ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out nint ppszName);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, uint flags, out nint phbm);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
        public PROPERTYKEY(Guid formatId, uint propertyId) { fmtid = formatId; pid = propertyId; }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(2)] public ushort reserved1;
        [FieldOffset(4)] public ushort reserved2;
        [FieldOffset(6)] public ushort reserved3;
        [FieldOffset(8)] public nint pointer;
        [FieldOffset(8)] public ulong scalar;
        [FieldOffset(16)] public long unionHigh;
    }

    private static class Ole32
    {
        internal const uint COINIT_APARTMENTTHREADED = 2;
        [DllImport("ole32.dll")] internal static extern int CoInitializeEx(nint pvReserved, uint dwCoInit);
        [DllImport("ole32.dll")] internal static extern void CoUninitialize();
        [DllImport("ole32.dll")] internal static extern int PropVariantClear(ref PROPVARIANT pvar);
    }

    private static class Shell32
    {
        [DllImport("shell32.dll")] internal static extern int SHGetDesktopFolder(out nint ppshf);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHParseDisplayName(string pszName, nint pbc, out nint ppidl, uint sfgaoIn, out uint psfgaoOut);
        [DllImport("shell32.dll")] internal static extern nint ILCombine(nint pidl1, nint pidl2);
        [DllImport("shell32.dll")] internal static extern int SHCreateItemFromIDList(nint pidl, ref Guid riid, out nint ppv);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHCreateItemFromParsingName(string pszPath, nint pbc, ref Guid riid, out nint ppv);
    }

    private static class Gdi32
    {
        [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool DeleteObject(nint ho);
    }
}
#endif
