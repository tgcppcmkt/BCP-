namespace TaskbarMeter;

internal static class Program
{
    internal const string RestartArgument = "--wait-for-previous-instance";

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        if (Application.IsDarkModeEnabled)
            ToolStripManager.RenderMode = ToolStripManagerRenderMode.System;

        Mutex instance;
        try
        {
            instance = new Mutex(false, @"Local\TaskbarMeter.Windows");
        }
        catch (UnauthorizedAccessException)
        {
            ShowAlreadyRunning();
            return;
        }
        using (instance)
        {
            bool acquired;
            try
            {
                acquired = instance.WaitOne(args.Contains(RestartArgument) ? 15000 : 0);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                ShowAlreadyRunning();
                return;
            }
            try
            {
                using var taskbar = new TaskbarContext();
                Application.Run(taskbar);
            }
            finally
            {
                instance.ReleaseMutex();
            }
        }
    }

    private static void ShowAlreadyRunning() =>
        MessageBox.Show($"{TaskbarContext.Title}は通知領域で実行中です。", TaskbarContext.Title,
            MessageBoxButtons.OK, MessageBoxIcon.Information);
}
