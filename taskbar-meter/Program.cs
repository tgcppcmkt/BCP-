namespace TaskbarMeter;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new Mutex(true, @"Local\TaskbarMeter.Windows", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show("CPU・GPU メーターは通知領域で実行中です。", TaskbarContext.Title,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        using var taskbar = new TaskbarContext();
        Application.Run(taskbar);
    }
}
