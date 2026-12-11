using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

internal static class FluentTheme
{
    internal static bool Dark(int mode)
    {
        if (mode != 0) return mode == 2;
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            return key != null && (key.GetValue("AppsUseLightTheme") as int? ?? 1) == 0;
    }

    internal static void Apply(Window window, int mode)
    {
        bool dark = Dark(mode);
        bool highContrast = SystemParameters.HighContrast;
        var surface = Hex(dark ? 0x202020 : 0xF4F4F4);
        var card = Hex(dark ? 0x2B2B2B : 0xFDFDFD);
        var ink = Hex(dark ? 0xF1F1F1 : 0x202020);
        var muted = Hex(dark ? 0xC3C3C3 : 0x595959);
        var control = Hex(dark ? 0x343434 : 0xFAFAFA);
        var hover = Hex(dark ? 0x414141 : 0xEEEEEE);
        var stroke = Hex(dark ? 0x424242 : 0xE3E3E3);
        var controls = Hex(dark ? 0x666666 : 0xCBCBCB);
        var system = SystemParameters.WindowGlassColor;
        var accent = Color.FromRgb(system.R, system.G, system.B);
        if (accent == Colors.Black || accent == Colors.White) accent = Hex(0x0067C0);
        for (int step = 0; Ratio(accent, surface) < 3.3 && step < 8; step++)
            accent = Blend(accent, dark ? Colors.White : Colors.Black, .17);

        if (highContrast)
        {
            card = control = surface = SystemColors.WindowColor;
            muted = ink = stroke = controls = SystemColors.WindowTextColor;
            accent = hover = SystemColors.HighlightColor;
        }
        bool mica = NativeFrame(window, dark, !highContrast);
        Put(window, "Surface", mica ? Colors.Transparent : surface);
        Put(window, "SolidSurface", surface);
        Put(window, "Card", card);
        Put(window, "Ink", ink);
        Put(window, "Muted", muted);
        Put(window, "Stroke", stroke);
        Put(window, "ControlStroke", controls);
        Put(window, "Control", control);
        Put(window, "Hover", highContrast ? Blend(surface, accent, .20) : hover);
        Put(window, "Accent", accent);
        Put(window, "OnAccent", Ratio(accent, Colors.White) >= Ratio(accent, Colors.Black) ? Colors.White : Colors.Black);
        Put(window, "AccentWash", Blend(card, accent, .13));
    }

    internal static bool NativeFrame(Window window, bool dark, bool mica)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return false;
        int darkMode = dark ? 1 : 0;
        SetAttribute(hwnd, 20, ref darkMode, sizeof(int));
        int background = mica ? 2 : 1;
        if (SetAttribute(hwnd, 38, ref background, sizeof(int)) < 0) return false;
        var margin = mica ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 } : new Margins();
        if (DwmExtendFrameIntoClientArea(hwnd, ref margin) < 0) return false;
        var source = HwndSource.FromHwnd(hwnd);
        if (mica && source != null) source.CompositionTarget.BackgroundColor = Colors.Transparent;
        return mica;
    }

    private static void Put(Window window, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        window.Resources[key] = brush;
    }

    private static Color Hex(int color)
    {
        return Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);
    }

    private static Color Blend(Color a, Color b, double amount)
    {
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * amount),
            (byte)(a.G + (b.G - a.G) * amount), (byte)(a.B + (b.B - a.B) * amount));
    }

    private static double Ratio(Color a, Color b)
    {
        double luminanceA = Luminance(a), luminanceB = Luminance(b);
        return (Math.Max(luminanceA, luminanceB) + .05) / (Math.Min(luminanceA, luminanceB) + .05);
    }

    private static double Luminance(Color color)
    {
        return Linear(color.R) * .2126 + Linear(color.G) * .7152 + Linear(color.B) * .0722;
    }

    private static double Linear(byte channel)
    {
        double n = channel / 255.0;
        return n <= .04045 ? n / 12.92 : Math.Pow((n + .055) / 1.055, 2.4);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { internal int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int SetAttribute(IntPtr window, int attribute, ref int value, int length);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);

#if INTERNAL_TEST
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    internal static void FlushComposition() { DwmFlush(); }
    internal static int Backdrop(IntPtr window)
    {
        int result;
        return DwmGetWindowAttribute(window, 38, out result, sizeof(int)) >= 0 ? result : -1;
    }
#endif
}
