#if INTERNAL_TEST
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class QualityCapture
{
    internal static void SaveWindow(IntPtr hwnd, string path)
    {
        RectNative bounds;
        if (DwmGetWindowAttribute(hwnd, 9, out bounds, Marshal.SizeOf(typeof(RectNative))) < 0)
            throw new InvalidOperationException("Cannot locate the rendered window.");
        using (var bitmap = new System.Drawing.Bitmap(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top))
        using (var canvas = System.Drawing.Graphics.FromImage(bitmap))
        {
            canvas.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bitmap.Size);
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    internal static void SaveScaled(FrameworkElement element, Brush background, string path, int dpi)
    {
        double scale = dpi / 96.0;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale),
            (int)Math.Ceiling(element.ActualHeight * scale), dpi, dpi, PixelFormats.Pbgra32);
        var canvas = new DrawingVisual();
        using (DrawingContext drawing = canvas.RenderOpen())
        {
            Rect bounds = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
            drawing.DrawRectangle(background, null, bounds);
            drawing.DrawRectangle(new VisualBrush(element), null, bounds);
        }
        bmp.Render(canvas);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using (FileStream output = File.Create(path)) encoder.Save(output);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RectNative { internal int Left, Top, Right, Bottom; }
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RectNative rectangle, int length);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr window);
}
#endif
