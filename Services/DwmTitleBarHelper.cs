using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace VibeSee.Services;

public static class DwmTitleBarHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const uint DwmwaColorDefault = 0xFFFFFFFF;

    public static void Apply(
        Window window,
        bool isWindowsAuto,
        bool isWindowsDark,
        bool useWindowsAccentCaption,
        Color accentColor,
        Color accentForegroundColor,
        Color captionColor,
        Color captionForegroundColor)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (Environment.OSVersion.Version.Build < 22000)
        {
            return;
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var immersiveDarkMode = (isWindowsAuto
            ? isWindowsDark
            : RelativeLuminance(captionColor) < 0.5) ? 1 : 0;
        TrySetAttribute(handle, DwmwaUseImmersiveDarkMode, ref immersiveDarkMode);

        var captionColorRef = isWindowsAuto
            ? useWindowsAccentCaption ? ToColorRef(accentColor) : DwmwaColorDefault
            : ToColorRef(captionColor);
        var textColorRef = isWindowsAuto
            ? useWindowsAccentCaption ? ToColorRef(accentForegroundColor) : DwmwaColorDefault
            : ToColorRef(captionForegroundColor);
        TrySetAttribute(handle, DwmwaCaptionColor, ref captionColorRef);
        TrySetAttribute(handle, DwmwaTextColor, ref textColorRef);
    }

    private static void TrySetAttribute(IntPtr handle, int attribute, ref int value)
    {
        try
        {
            DwmSetWindowAttribute(handle, attribute, ref value, Marshal.SizeOf<int>());
        }
        catch (Exception exception) when (exception is DllNotFoundException or
                                           EntryPointNotFoundException or
                                           COMException)
        {
        }
    }

    private static void TrySetAttribute(IntPtr handle, int attribute, ref uint value)
    {
        try
        {
            DwmSetWindowAttribute(handle, attribute, ref value, Marshal.SizeOf<uint>());
        }
        catch (Exception exception) when (exception is DllNotFoundException or
                                           EntryPointNotFoundException or
                                           COMException)
        {
        }
    }

    private static uint ToColorRef(Color color) =>
        ((uint)color.B << 16) | ((uint)color.G << 8) | color.R;

    private static double RelativeLuminance(Color color)
    {
        static double ToLinear(byte value)
        {
            var channel = value / 255.0;
            return channel <= 0.04045
                ? channel / 12.92
                : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * ToLinear(color.R) +
               0.7152 * ToLinear(color.G) +
               0.0722 * ToLinear(color.B);
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int value,
        int valueSize);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref uint value,
        int valueSize);
}
