using Microsoft.Win32;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;
using Windows.UI.ViewManagement;

namespace TaskbarMeter;

internal static class TrayArtwork
{
    private const int GridSize = 16;
    private const int BarLeft = 7;
    private const int BarWidth = 8;

    private static readonly string[] CpuLabel = ["01111", "11000", "11000", "11000", "11000", "01111"];
    private static readonly string[] GpuLabel = ["01111", "11000", "11000", "11011", "11001", "01111"];
    private static UISettings? uiSettings;

    public static bool UsesLightTheme()
    {
        if (SystemInformation.HighContrast)
            return false;

        try
        {
            // The taskbar follows the Windows mode, which can differ from the app mode.
            const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return Registry.GetValue(Personalize, "SystemUsesLightTheme", 0) is 1;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public static Color GetAccentColor()
    {
        if (SystemInformation.HighContrast)
            return Color.Empty;

        try
        {
            Windows.UI.Color accent = (uiSettings ??= new UISettings()).GetColorValue(UIColorType.Accent);
            return Color.FromArgb(accent.R, accent.G, accent.B);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            return Color.Empty;
        }
    }

    public static Icon Create(int? cpuLoad, int? gpuLoad, bool lightTheme, Color accent)
    {
        int size = Math.Max(GridSize, SystemInformation.SmallIconSize.Width);
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            using var background = new SolidBrush(lightTheme ? Color.FromArgb(245, 247, 250) : Color.FromArgb(24, 29, 38));
            Color trackColor = lightTheme ? Color.FromArgb(128, 142, 162) : Color.FromArgb(96, 112, 134);
            Color readableAccent = accent.IsEmpty ? Color.Empty : AdjustAccent(accent, trackColor, lightTheme, minimumContrast: 3);
            using var cpu = new SolidBrush(readableAccent.IsEmpty
                ? (lightTheme ? Color.FromArgb(0, 65, 102) : Color.FromArgb(118, 226, 255))
                : readableAccent);
            using var gpu = new SolidBrush(readableAccent.IsEmpty
                ? (lightTheme ? Color.FromArgb(40, 73, 25) : Color.FromArgb(213, 245, 146))
                : readableAccent);
            using var track = new SolidBrush(trackColor);
            using var unavailable = new SolidBrush(lightTheme ? Color.FromArgb(78, 90, 107) : Color.FromArgb(181, 190, 204));

            Fill(graphics, background, size, 2, 0, 12, 16);
            Fill(graphics, background, size, 1, 1, 14, 14);
            Fill(graphics, background, size, 0, 2, 16, 12);

            DrawMeter(graphics, size, CpuLabel, 1, cpuLoad, cpu, track, unavailable);
            DrawMeter(graphics, size, GpuLabel, 9, gpuLoad, gpu, track, unavailable);
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Icon view = Icon.FromHandle(handle);
            return (Icon)view.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public static Color GetReadableTextAccent(Color accent, Color background)
    {
        if (accent.IsEmpty)
            return Color.Empty;

        const double MinimumContrast = 4.5;
        double surface = RelativeLuminance(background) + 0.05;
        double text = RelativeLuminance(accent) + 0.05;
        if (Math.Max(surface, text) / Math.Min(surface, text) >= MinimumContrast)
            return accent;

        bool darken = surface / 0.05 >= 1.05 / surface;
        return AdjustAccent(accent, background, darken, MinimumContrast);
    }

    private static Color AdjustAccent(Color accent, Color background, bool darken, double minimumContrast)
    {
        double backgroundLuminance = RelativeLuminance(background) + 0.05;
        double limit = darken ? backgroundLuminance / minimumContrast : backgroundLuminance * minimumContrast;
        bool IsReadable(Color color) => darken
            ? RelativeLuminance(color) + 0.05 <= limit
            : RelativeLuminance(color) + 0.05 >= limit;

        if (IsReadable(accent))
            return accent;

        // Find the smallest blend toward black or white that meets the requested contrast.
        int target = darken ? 0 : 255;
        const int Steps = 255;
        Color Blend(int amount) => Color.FromArgb(BlendChannel(accent.R, amount),
            BlendChannel(accent.G, amount), BlendChannel(accent.B, amount));
        int BlendChannel(int channel, int amount) => (channel * (Steps - amount) + target * amount) / Steps;

        int low = 1;
        int high = Steps;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (IsReadable(Blend(middle)))
                high = middle;
            else
                low = middle + 1;
        }

        return Blend(low);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Linear(int channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static void DrawMeter(Graphics graphics, int size, string[] label, int top, int? load,
        Brush accent, Brush track, Brush unavailable)
    {
        for (int row = 0; row < label.Length; row++)
        {
            for (int column = 0; column < label[row].Length; column++)
            {
                if (label[row][column] == '1')
                    Fill(graphics, accent, size, 1 + column, top + row, 1, 1);
            }
        }

        if (load is not int value)
        {
            Fill(graphics, unavailable, size, BarLeft + 2, top + 2, 4, 2);
            return;
        }

        Fill(graphics, track, size, BarLeft, top + 1, BarWidth, 4);
        int percent = Math.Clamp(value, 0, 100);
        if (percent > 0)
            Fill(graphics, accent, size, BarLeft, top + 1, 1 + percent * (BarWidth - 1) / 100, 4);
    }

    private static void Fill(Graphics graphics, Brush brush, int size, int x, int y, int width, int height)
    {
        int left = Scale(x, size);
        int top = Scale(y, size);
        graphics.FillRectangle(brush, left, top, Scale(x + width, size) - left, Scale(y + height, size) - top);
    }

    private static int Scale(int coordinate, int size) => (coordinate * size + GridSize / 2) / GridSize;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
