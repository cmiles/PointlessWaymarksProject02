using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PwMapLayers.Services;

public record FileDialogResult(bool IsCancelled, bool Failed, List<string> Paths);

/// <summary>
/// Provides native Windows File Open and Folder Picker dialogs using IFileOpenDialog (Vista+)
/// without requiring Windows Forms or WPF dependencies.
/// </summary>
public static class FileDialogService
{
    public static FileDialogResult PickFiles(
        string title,
        (string Name, string Spec)[]? filters = null,
        bool multiselect = true,
        string? initialDirectory = null)
    {
        return RunOnStaThread(() => OperatingSystem.IsWindows()
            ? ShowDialogCore(
                title,
                pickFolders: false,
                multiselect: multiselect,
                filters: filters,
                initialDirectory: initialDirectory)
            : new FileDialogResult(false, true, []));
    }

    public static FileDialogResult PickFolder(
        string title,
        string? initialDirectory = null)
    {
        return RunOnStaThread(() => OperatingSystem.IsWindows()
            ? ShowDialogCore(
                title,
                pickFolders: true,
                multiselect: false,
                filters: null,
                initialDirectory: initialDirectory)
            : new FileDialogResult(false, true, []));
    }

    public static FileDialogResult PickSaveFile(
        string title,
        string? defaultFileName = null,
        string? defaultExtension = null,
        (string Name, string Spec)[]? filters = null,
        string? initialDirectory = null)
    {
        return RunOnStaThread(() => OperatingSystem.IsWindows()
            ? ShowSaveDialogCore(
                title,
                defaultFileName,
                defaultExtension,
                filters,
                initialDirectory)
            : new FileDialogResult(false, true, []));
    }

    private static FileDialogResult RunOnStaThread(Func<FileDialogResult> action)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new FileDialogResult(false, true, []);
        }

        FileDialogResult result = new(false, true, []);
        Exception? threadEx = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            return new FileDialogResult(false, true, []);
        }

        return result;
    }

    [SupportedOSPlatform("windows")]
    private static FileDialogResult ShowDialogCore(
        string title,
        bool pickFolders,
        bool multiselect,
        (string Name, string Spec)[]? filters,
        string? initialDirectory)
    {
        IFileOpenDialog? dialog = null;
        IShellItem? defaultFolderItem = null;
        IShellItemArray? resultsArray = null;
        IShellItem? singleItem = null;

        try
        {
            var dialogObj = new FileOpenDialogCoClass();
            dialog = (IFileOpenDialog)dialogObj;

            dialog.GetOptions(out var options);
            options |= FOS.FOS_FORCEFILESYSTEM | FOS.FOS_PATHMUSTEXIST | FOS.FOS_NOCHANGEDIR;

            if (pickFolders)
            {
                options |= FOS.FOS_PICKFOLDERS;
            }
            else
            {
                options |= FOS.FOS_FILEMUSTEXIST;
                if (multiselect)
                {
                    options |= FOS.FOS_ALLOWMULTISELECT;
                }
            }

            dialog.SetOptions(options);
            if (!string.IsNullOrWhiteSpace(title))
            {
                dialog.SetTitle(title);
            }

            if (!pickFolders && filters != null && filters.Length > 0)
            {
                var specs = filters
                    .Select(f => new COMDLG_FILTERSPEC { pszName = f.Name, pszSpec = f.Spec })
                    .ToArray();
                dialog.SetFileTypes((uint)specs.Length, specs);
                dialog.SetFileTypeIndex(1);
            }

            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            {
                var shellItemGuid = typeof(IShellItem).GUID;
                int hrFolder = SHCreateItemFromParsingName(initialDirectory, IntPtr.Zero, ref shellItemGuid, out defaultFolderItem);
                if (hrFolder == 0 && defaultFolderItem != null)
                {
                    dialog.SetFolder(defaultFolderItem);
                }
            }

            uint hrShow = dialog.Show(IntPtr.Zero);
            if (hrShow == HResultCancelled)
            {
                return new FileDialogResult(IsCancelled: true, Failed: false, []);
            }

            if (hrShow != 0)
            {
                return new FileDialogResult(IsCancelled: false, Failed: true, []);
            }

            var paths = new List<string>();
            if (!pickFolders && multiselect)
            {
                dialog.GetResults(out resultsArray);
                if (resultsArray != null)
                {
                    resultsArray.GetCount(out uint count);
                    for (uint i = 0; i < count; i++)
                    {
                        IShellItem? item = null;
                        try
                        {
                            resultsArray.GetItemAt(i, out item);
                            var path = GetItemFileSystemPath(item);
                            if (!string.IsNullOrWhiteSpace(path))
                            {
                                paths.Add(path);
                            }
                        }
                        finally
                        {
                            if (item != null) Marshal.ReleaseComObject(item);
                        }
                    }
                }
            }
            else
            {
                dialog.GetResult(out singleItem);
                var path = GetItemFileSystemPath(singleItem);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    paths.Add(path);
                }
            }

            return new FileDialogResult(IsCancelled: paths.Count == 0, Failed: false, paths);
        }
        catch
        {
            return new FileDialogResult(IsCancelled: false, Failed: true, []);
        }
        finally
        {
            if (singleItem != null) Marshal.ReleaseComObject(singleItem);
            if (resultsArray != null) Marshal.ReleaseComObject(resultsArray);
            if (defaultFolderItem != null) Marshal.ReleaseComObject(defaultFolderItem);
            if (dialog != null) Marshal.ReleaseComObject(dialog);
        }
    }

    private static string? GetItemFileSystemPath(IShellItem? item)
    {
        if (item == null) return null;
        IntPtr pszName = IntPtr.Zero;
        try
        {
            item.GetDisplayName(SIGDN.SIGDN_FILESYSPATH, out pszName);
            return pszName != IntPtr.Zero ? Marshal.PtrToStringUni(pszName) : null;
        }
        finally
        {
            if (pszName != IntPtr.Zero) Marshal.FreeCoTaskMem(pszName);
        }
    }

    private const uint HResultCancelled = 0x800704C7;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

    [SupportedOSPlatform("windows")]
    private static FileDialogResult ShowSaveDialogCore(
        string title,
        string? defaultFileName,
        string? defaultExtension,
        (string Name, string Spec)[]? filters,
        string? initialDirectory)
    {
        IFileDialog? dialog = null;
        IShellItem? defaultFolderItem = null;
        IShellItem? singleItem = null;

        try
        {
            var dialogObj = new FileSaveDialogCoClass();
            dialog = (IFileDialog)dialogObj;

            dialog.GetOptions(out var options);
            options |= FOS.FOS_FORCEFILESYSTEM | FOS.FOS_PATHMUSTEXIST | FOS.FOS_NOCHANGEDIR | FOS.FOS_OVERWRITEPROMPT;
            dialog.SetOptions(options);

            if (!string.IsNullOrWhiteSpace(title))
            {
                dialog.SetTitle(title);
            }

            if (filters != null && filters.Length > 0)
            {
                var specs = filters
                    .Select(f => new COMDLG_FILTERSPEC { pszName = f.Name, pszSpec = f.Spec })
                    .ToArray();
                dialog.SetFileTypes((uint)specs.Length, specs);
                dialog.SetFileTypeIndex(1);
            }

            if (!string.IsNullOrWhiteSpace(defaultExtension))
            {
                dialog.SetDefaultExtension(defaultExtension.TrimStart('.'));
            }

            if (!string.IsNullOrWhiteSpace(defaultFileName))
            {
                dialog.SetFileName(defaultFileName);
            }

            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            {
                var shellItemGuid = typeof(IShellItem).GUID;
                int hrFolder = SHCreateItemFromParsingName(initialDirectory, IntPtr.Zero, ref shellItemGuid, out defaultFolderItem);
                if (hrFolder == 0 && defaultFolderItem != null)
                {
                    dialog.SetFolder(defaultFolderItem);
                }
            }

            uint hrShow = dialog.Show(IntPtr.Zero);
            if (hrShow == HResultCancelled)
            {
                return new FileDialogResult(IsCancelled: true, Failed: false, []);
            }

            if (hrShow != 0)
            {
                return new FileDialogResult(IsCancelled: false, Failed: true, []);
            }

            dialog.GetResult(out singleItem);
            var path = GetItemFileSystemPath(singleItem);
            var paths = string.IsNullOrWhiteSpace(path) ? new List<string>() : new List<string> { path };

            return new FileDialogResult(IsCancelled: paths.Count == 0, Failed: false, paths);
        }
        catch
        {
            return new FileDialogResult(IsCancelled: false, Failed: true, []);
        }
        finally
        {
            if (singleItem != null) Marshal.ReleaseComObject(singleItem);
            if (defaultFolderItem != null) Marshal.ReleaseComObject(defaultFolderItem);
            if (dialog != null) Marshal.ReleaseComObject(dialog);
        }
    }

    [ComImport]
    [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    [ClassInterface(ClassInterfaceType.None)]
    private class FileOpenDialogCoClass
    {
    }

    [ComImport]
    [Guid("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B")]
    [ClassInterface(ClassInterfaceType.None)]
    private class FileSaveDialogCoClass
    {
    }

    [ComImport]
    [Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        // IModalWindow
        [PreserveSig]
        uint Show([In] IntPtr hwndOwner);

        // IFileDialog
        void SetFileTypes([In] uint cFileTypes, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] COMDLG_FILTERSPEC[] rgFilterSpec);
        void SetFileTypeIndex([In] uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise([In] IntPtr pfde, out uint pdwCookie);
        void Unadvise([In] uint dwCookie);
        void SetOptions([In] FOS fos);
        void GetOptions(out FOS pfos);
        void SetDefaultFolder([In] IShellItem psi);
        void SetFolder([In] IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([In, MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([In, MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace([In] IShellItem psi, int fdap);
        void SetDefaultExtension([In, MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close([In] int hr);
        void SetClientGuid([In] ref Guid guid);
        void ClearClientData();
        void SetFilter([In] IntPtr pFilter);
    }

    [ComImport]
    [Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        // IModalWindow
        [PreserveSig]
        uint Show([In] IntPtr hwndOwner);

        // IFileDialog
        void SetFileTypes([In] uint cFileTypes, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] COMDLG_FILTERSPEC[] rgFilterSpec);
        void SetFileTypeIndex([In] uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise([In] IntPtr pfde, out uint pdwCookie);
        void Unadvise([In] uint dwCookie);
        void SetOptions([In] FOS fos);
        void GetOptions(out FOS pfos);
        void SetDefaultFolder([In] IShellItem psi);
        void SetFolder([In] IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([In, MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([In, MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace([In] IShellItem psi, int fdap);
        void SetDefaultExtension([In, MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close([In] int hr);
        void SetClientGuid([In] ref Guid guid);
        void ClearClientData();
        void SetFilter([In] IntPtr pFilter);

        // IFileOpenDialog
        void GetResults(out IShellItemArray ppenum);
        void GetSelectedItems(out IShellItemArray ppsai);
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler([In] IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName([In] SIGDN sigdnName, out IntPtr ppszName);
        void GetAttributes([In] uint sfgaoMask, out uint psfgaoAttribs);
        void Compare([In] IShellItem psi, [In] uint hint, out int piOrder);
    }

    [ComImport]
    [Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler([In] IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, out IntPtr ppvOut);
        void GetPropertyStore([In] int flags, [In] ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList([In] IntPtr keyType, [In] ref Guid riid, out IntPtr ppv);
        void GetAttributes([In] int AttribFlags, [In] uint sfgaoMask, out uint psfgaoAttribs);
        void GetCount(out uint pdwNumItems);
        void GetItemAt([In] uint dwIndex, out IShellItem ppsi);
        void EnumItems(out IntPtr ppenumShellItems);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct COMDLG_FILTERSPEC
    {
        public string pszName;
        public string pszSpec;
    }

    private enum SIGDN : uint
    {
        SIGDN_FILESYSPATH = 0x80058000
    }

    [Flags]
    private enum FOS : uint
    {
        FOS_OVERWRITEPROMPT = 0x00000002,
        FOS_NOCHANGEDIR = 0x00000008,
        FOS_PICKFOLDERS = 0x00000020,
        FOS_FORCEFILESYSTEM = 0x00000040,
        FOS_ALLOWMULTISELECT = 0x00000200,
        FOS_PATHMUSTEXIST = 0x00000800,
        FOS_FILEMUSTEXIST = 0x00001000,
        FOS_DONTADDTORECENT = 0x02000000
    }
}
