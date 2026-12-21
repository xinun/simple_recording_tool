namespace MeetRecorder;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--apply-update", var parent] && int.TryParse(parent, out var parentId))
            return PortableUpdate.ApplyWhenClosed(parentId);

        using var form = new MainForm();
        if (args is ["--finish-update", var token, var helper] && int.TryParse(helper, out var helperId))
            form.Shown += (_, _) => _ = Task.Run(() => PortableUpdate.CleanAfterRestartAsync(token, helperId));
        Application.Run(form);
        return 0;
    }
}
