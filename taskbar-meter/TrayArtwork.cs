using Microsoft.Win32;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;

namespace TaskbarMeter;

internal static class TrayArtwork
{
    private const int GridSize = 16;
    private const int BarLeft = 7;
    private const int BarWidth = 8;

    private static readonly string[] CpuLabel = ["01111", "11000", "11000", "11000", "11000", "01111"];
    private static readonly string[] GpuLabel = ["01111", "11000", "11000", "11011", "11001", "01111"];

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

    public static Icon Create(int? cpuLoad, int? gpuLoad, bool lightTheme)
    {
        int size = Math.Max(GridSize, SystemInformation.SmallIconSize.Width);
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            using var background = new SolidBrush(lightTheme ? Color.FromArgb(245, 247, 250) : Color.FromArgb(24, 29, 38));
            using var cpu = new SolidBrush(lightTheme ? Color.FromArgb(0, 65, 102) : Color.FromArgb(118, 226, 255));
            using var gpu = new SolidBrush(lightTheme ? Color.FromArgb(40, 73, 25) : Color.FromArgb(213, 245, 146));
            using var track = new SolidBrush(lightTheme ? Color.FromArgb(128, 142, 162) : Color.FromArgb(96, 112, 134));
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
