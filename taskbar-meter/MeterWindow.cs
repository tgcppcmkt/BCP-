namespace TaskbarMeter;

internal sealed class MeterWindow : Form
{
    private readonly Label cpuLoad = ValueLabel("CPU 使用率");
    private readonly Label cpuTemp = ValueLabel("CPU 温度");
    private readonly Label gpuLoad = ValueLabel("GPU 使用率");
    private readonly Label gpuTemp = ValueLabel("GPU 温度");
    private readonly Label cpuMax = ValueLabel("CPU 最高温度");
    private readonly Label cpuMin = ValueLabel("CPU 最低温度");
    private readonly Label gpuMax = ValueLabel("GPU 最高温度");
    private readonly Label gpuMin = ValueLabel("GPU 最低温度");
    private readonly LinkLabel help = new() { Text = "CPU温度を確認", AutoSize = true, Visible = false };
    private readonly Label source = Cell("");
    private string? hint;

    public MeterWindow()
    {
        Text = TaskbarContext.Title;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        ShowInTaskbar = false;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var grid = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8),
            ColumnCount = 5,
            RowCount = 5
        };
        grid.Controls.Add(Cell("使用率"), 1, 0);
        grid.Controls.Add(Cell("温度"), 2, 0);
        grid.Controls.Add(Cell("最高温度"), 3, 0);
        grid.Controls.Add(Cell("最低温度"), 4, 0);
        grid.Controls.Add(Cell("CPU"), 0, 1);
        grid.Controls.Add(cpuLoad, 1, 1);
        grid.Controls.Add(cpuTemp, 2, 1);
        grid.Controls.Add(cpuMax, 3, 1);
        grid.Controls.Add(cpuMin, 4, 1);
        grid.Controls.Add(Cell("GPU"), 0, 2);
        grid.Controls.Add(gpuLoad, 1, 2);
        grid.Controls.Add(gpuTemp, 2, 2);
        grid.Controls.Add(gpuMax, 3, 2);
        grid.Controls.Add(gpuMin, 4, 2);
        help.Margin = new Padding(4, 6, 4, 2);
        if (Application.IsDarkModeEnabled)
        {
            help.LinkColor = SystemColors.ControlText;
            help.ActiveLinkColor = SystemColors.ControlText;
            help.LinkBehavior = LinkBehavior.AlwaysUnderline;
        }
        help.LinkClicked += (_, _) =>
        {
            if (hint is not null)
                MessageBox.Show(this, hint, "CPU温度の確認", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        grid.Controls.Add(source, 0, 3);
        grid.SetColumnSpan(source, grid.ColumnCount);
        grid.Controls.Add(help, 0, 4);
        grid.SetColumnSpan(help, grid.ColumnCount);
        Controls.Add(grid);
    }

    private static Label Cell(string text) => new()
    {
        Text = text, AutoSize = true, Margin = new Padding(4, 3, 4, 3)
    };

    private static Label ValueLabel(string name)
    {
        Label label = Cell("—");
        label.AccessibleName = name;
        label.MinimumSize = new Size(54, 0);
        return label;
    }

    public void SetReadings(string cpuPercent, string cpuDegrees, string gpuPercent, string gpuDegrees, string? cpuHint, string? cpuSource)
    {
        cpuLoad.Text = cpuPercent;
        cpuTemp.Text = cpuDegrees;
        gpuLoad.Text = gpuPercent;
        gpuTemp.Text = gpuDegrees;
        source.Text = cpuSource is null ? "" : $"温度の取得元　{cpuSource}";
        source.Visible = cpuSource is not null;
        hint = cpuHint;
        help.Visible = hint is not null;
    }

    public void SetTemperatureExtrema((string Maximum, string Minimum) cpu, (string Maximum, string Minimum) gpu)
    {
        cpuMax.Text = cpu.Maximum;
        cpuMin.Text = cpu.Minimum;
        gpuMax.Text = gpu.Maximum;
        gpuMin.Text = gpu.Minimum;
    }

    public void ShowNear(Point anchor)
    {
        Rectangle area = Screen.FromPoint(anchor).WorkingArea;
        Location = anchor;
        Show();
        Location = new Point(
            Math.Clamp(anchor.X - Width, area.Left, Math.Max(area.Left, area.Right - Width)),
            Math.Clamp(anchor.Y - Height, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }
}
