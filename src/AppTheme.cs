using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

static class AppTheme
{
    public static readonly SolidColorBrush Background = Brush("#0E0E12");
    public static readonly SolidColorBrush Surface = Brush("#19171D");
    public static readonly SolidColorBrush Ink = Brush("#F6EFF2");
    public static readonly SolidColorBrush Muted = Brush("#B3A0A9");
    public static readonly SolidColorBrush Accent = Brush("#F23E53");
    public static readonly SolidColorBrush Border = Brush("#8F7480");
    public static readonly SolidColorBrush Selected = Brush("#401B27");
    static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze(); return brush;
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    public static void DarkTitle(Window window)
    {
        window.SourceInitialized += delegate
        {
            try
            {
                int dark = 1;
                var handle = new WindowInteropHelper(window).Handle;
                if (DwmSetWindowAttribute(handle, 20, ref dark, 4) != 0)
                    DwmSetWindowAttribute(handle, 19, ref dark, 4);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        };
    }
}
