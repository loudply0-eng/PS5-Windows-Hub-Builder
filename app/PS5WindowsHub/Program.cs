using System.Windows.Forms;

namespace PS5WindowsHub;
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
#if QA_STABLE_SHAPE
        if(args.Length==1 && args[0]=="--qa-package-contract" && StableShapeQa.IsHostedContract())
        {
            ApplicationConfiguration.Initialize();
            return StableShapeQa.RunHostedContract();
        }
        // No ordinary-host launch, updater health-check, or user confirmation bypass.
        if(!StableShapeQa.IsGuestRuntime(args))return 90;
        ApplicationConfiguration.Initialize();
#else
        ApplicationConfiguration.Initialize();
        if (args.Length == 1 && string.Equals(args[0], "--diagnostics-qa", StringComparison.Ordinal))
            return DiagnosticsSettingsQa.Run();
#endif
        var isHealthCheck = args.Length == 1 &&
            string.Equals(args[0], "--health-check", StringComparison.Ordinal);

        using var instanceMutex = new Mutex(
            initiallyOwned: true,
            name: @"Local\PS5WindowsHub.DiagnosticsPreview.AppInstance",
            createdNew: out var createdNew);

        if (!createdNew)
        {
            if (isHealthCheck) return 5;
            MessageBox.Show(
                "PS5 WINDOWS HUB is already running.",
                "PS5 WINDOWS HUB",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return 0;
        }

        if (isHealthCheck)
        {
            try
            {
                using var form = new MainForm();
                form.CreateControl();
                var baseDirectory = AppContext.BaseDirectory;
                return File.Exists(Path.Combine(baseDirectory, "relinker.exe")) &&
                    File.Exists(Path.Combine(baseDirectory, "PS5WindowsHub.Updater.exe")) ? 0 : 3;
            }
            catch
            {
                return 4;
            }
        }

        using var updateMutex = new Mutex(
            initiallyOwned: false,
            name: @"Local\PS5WindowsHub.DiagnosticsPreview.UpdateTransaction");
        var ownsUpdateMutex = false;
        try
        {
            try { ownsUpdateMutex = updateMutex.WaitOne(0); }
            catch (AbandonedMutexException) { ownsUpdateMutex = true; }

            if (!ownsUpdateMutex)
            {
                MessageBox.Show(
                    "PS5 WINDOWS HUB is currently updating. Please try again in a moment.",
                    "PS5 WINDOWS HUB",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return 6;
            }

            SandboxRuntimeConfig? runtime = null;
            try { runtime = SandboxRuntimeConfig.Parse(args); }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { }
            Application.Run(new MainForm(sandboxConfig: runtime));
            return 0;
        }
        finally
        {
            if (ownsUpdateMutex)
                updateMutex.ReleaseMutex();
        }
    }
}
