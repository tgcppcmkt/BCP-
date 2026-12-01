using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarMeter;

internal static class TrayArtwork
{
    private const int GridSize = 16;
    private const int DigitWidth = 3;
    private const int DigitSpacing = 1;

    private static readonly string[][] Digits =
    [
        ["111", "101", "101", "101", "111"],
        ["010", "110", "010", "010", "111"],
        ["111", "001", "111", "100", "111"],
        ["111", "001", "111", "001", "111"],
        ["101", "101", "111", "001", "001"],
        ["111", "100", "111", "001", "111"],
        ["111", "100", "111", "101", "111"],
        ["111", "001", "010", "010", "010"],
        ["111", "101", "111", "101", "111"],
        ["111", "101", "111", "001", "111"]
    ];

    private static readonly string[] Dash = ["000", "000", "111", "000", "000"];
    private static readonly string[] Cpu = ["011", "100", "100", "100", "011"];
    private static readonly string[] Gpu = ["011", "100", "101", "101", "011"];
    private static readonly string[] Percent = ["11001", "11010", "00100", "01011", "10011"];
    private static readonly string[] Degrees = ["111", "101", "111", "000", "000"];
    private static readonly int[] LabelRowHeights = [1, 1, 1, 1, 1];
    private static readonly int[] ValueRowHeights = [1, 2, 1, 2, 1];

    public static Icon Create(int metric, int? value)
    {
        if (metric is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(metric));
        }

        int size = Math.Max(GridSize, SystemInformation.SmallIconSize.Width);
        bool cpu = metric < 2;
        bool temperature = metric % 2 != 0;
        using var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            using var background = new SolidBrush(Color.FromArgb(24, 29, 38));
            using var label = new SolidBrush(cpu ? Color.FromArgb(118, 226, 255) : Color.FromArgb(213, 245, 146));
            using var digits = new SolidBrush(Color.FromArgb(248, 249, 252));

            Fill(graphics, background, size, 2, 0, 12, 16);
            Fill(graphics, background, size, 1, 1, 14, 14);
            Fill(graphics, background, size, 0, 2, 16, 12);

            DrawGlyph(graphics, label, size, cpu ? Cpu : Gpu, 3, 1, LabelRowHeights);
            DrawGlyph(graphics, label, size, temperature ? Degrees : Percent, 8, 1, LabelRowHeights);

            string formatted = value?.ToString(CultureInfo.InvariantCulture) ?? "-";
            if (formatted.Length > 4)
            {
                formatted = "-";
            }

            int valueWidth = formatted.Length * (DigitWidth + DigitSpacing) - DigitSpacing;
            int x = (GridSize - valueWidth) / 2;
            foreach (char character in formatted)
            {
                string[] glyph = character == '-' ? Dash : Digits[character - '0'];
                DrawGlyph(graphics, digits, size, glyph, x, 7, ValueRowHeights);
                x += DigitWidth + DigitSpacing;
            }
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

    private static void DrawGlyph(Graphics graphics, Brush brush, int size, string[] glyph, int x, int y, int[] rowHeights)
    {
        for (int row = 0; row < glyph.Length; row++)
        {
            for (int column = 0; column < glyph[row].Length; column++)
            {
                if (glyph[row][column] == '1')
                {
                    Fill(graphics, brush, size, x + column, y, 1, rowHeights[row]);
                }
            }

            y += rowHeights[row];
        }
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
