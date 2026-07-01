using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace PandaWOW.Launcher.Services;

internal static partial class X11WindowHints
{
    private const int PropertyModeReplace = 0;
    private const int AtomFormat = 32;

    public static void MarkAsUtilityWindow(Window window)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var platformHandle = window.TryGetPlatformHandle();
        if (platformHandle is null || platformHandle.HandleDescriptor != "XID")
        {
            return;
        }

        var display = XOpenDisplay(0);
        if (display == 0)
        {
            return;
        }

        try
        {
            var windowTypeProperty = XInternAtom(display, "_NET_WM_WINDOW_TYPE", 0);
            var utilityWindowType = XInternAtom(display, "_NET_WM_WINDOW_TYPE_UTILITY", 0);
            var atomType = XInternAtom(display, "ATOM", 0);

            var value = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(value, utilityWindowType);
                XChangeProperty(
                    display,
                    platformHandle.Handle,
                    windowTypeProperty,
                    atomType,
                    AtomFormat,
                    PropertyModeReplace,
                    value,
                    1);
                XFlush(display);
            }
            finally
            {
                Marshal.FreeHGlobal(value);
            }
        }
        finally
        {
            XCloseDisplay(display);
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint displayName);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XInternAtom(nint display, string atomName, int onlyIfExists);

    [LibraryImport("libX11.so.6")]
    private static partial int XChangeProperty(
        nint display,
        nint window,
        nint property,
        nint type,
        int format,
        int mode,
        nint data,
        int elementCount);

    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);
}
