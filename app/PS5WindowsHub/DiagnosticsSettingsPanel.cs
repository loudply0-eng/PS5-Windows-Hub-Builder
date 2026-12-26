using System.Security.Cryptography;
using System.Diagnostics;
using System.Text;
using System.Drawing;
using System.Windows.Forms;

namespace PS5WindowsHub;

internal sealed record DiagnosticFile(string Name, long Bytes, string Sha256);
internal sealed record DiagnosticResult(string Name, string Status, string Detail);
internal sealed record DiagnosticBaseline(string Version, DiagnosticFile[] Files);

internal static class HubIntegrityDiagnostics
{
    // Exact authenticated stable baselines already verified by the standalone diagnostic tool.
    // Preview files are deliberately NOT treated as the stable package.
    internal static readonly DiagnosticBaseline OriginalPs5 = new("0.1.6", new[]
    {
        new DiagnosticFile("PS5-Windows-Hub.exe", 162698240, "b15efd0d5b8f0aee5bda2a2be97da01b07f57559d2546fcb218fabfc6a47a0eb"),
        new DiagnosticFile("PS5-Windows-Hub.dll", 252416, "31d5c08ade1fee27937cb73a80e9a3a2bdb0f4c74ecac289aa0a63aab41fced1")
    });

    internal static DiagnosticResult Scan(string folder, DiagnosticFile item)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name != Path.GetFileName(item.Name) ||
                item.Name is "." or ".." || item.Name.Contains(':'))
                return new(item.Name, "REJECTED", "Invalid file name.");
            if (!Path.IsPathFullyQualified(folder))
                return new(item.Name, "REJECTED", "Choose an absolute local folder.");
            var full = Path.GetFullPath(folder);
            var volume = Path.GetPathRoot(full);
            if (volume is null || volume.Length != 3 || volume[1] != ':' || volume[2] != Path.DirectorySeparatorChar)
                return new(item.Name, "REJECTED", "Network/device paths are not read.");
            var type = new DriveInfo(volume).DriveType;
            if (type is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
                return new(item.Name, "REJECTED", "Only local drives are read.");
            if (!Directory.Exists(full)) return new(item.Name, "MISSING", "Folder not found.");
            // Reject reparse points along the entire chosen path, not only the leaf.
            for (DirectoryInfo? dir = new DirectoryInfo(full); dir is not null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    return new(item.Name, "REJECTED", "Linked folder; select a physical folder.");
            var path = Path.Combine(full, item.Name);
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                return new(item.Name, "REJECTED", "Linked file or directory is not read.");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                128 * 1024, FileOptions.SequentialScan);
            var length = stream.Length;
            if (length != item.Bytes)
                return new(item.Name, "DIFFERENT", $"Size {length:N0}; expected {item.Bytes:N0}. This may be another release.");
            var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            return new(item.Name, hash == item.Sha256 ? "EXACT" : "DIFFERENT", $"Bytes {length:N0} | SHA-256 {hash}");
        }
        catch (FileNotFoundException) { return new(item.Name, "MISSING", "Expected file not found."); }
        catch (DirectoryNotFoundException) { return new(item.Name, "MISSING", "Folder not found."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return new(item.Name, "UNAVAILABLE", ex.GetType().Name + "; no file changes."); }
    }
}

internal sealed class DiagnosticsSettingsPanel : UserControl
{
    private readonly DiagnosticBaseline baseline;
    private readonly TextBox folder = new() { Name = "DiagnosticFolder", ReadOnly = true, Dock = DockStyle.Fill };
    private readonly TextBox report = new()
    {
        Name = "DiagnosticReport", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10F), WordWrap = true, BackColor = Color.White,
        ForeColor = Color.FromArgb(28, 43, 63), RightToLeft = RightToLeft.No
    };
    private readonly Button choose = new() { Name = "DiagnosticChoose", Text = "اختيار مجلد البرنامج", Dock = DockStyle.Fill };
    private readonly Button scan = new() { Name = "DiagnosticScan", Text = "فحص الملفات", Dock = DockStyle.Fill, Enabled = false };
    private readonly Button copy = new() { Name = "DiagnosticCopy", Text = "نسخ التقرير", Dock = DockStyle.Fill, Enabled = false };
    private bool busy;

    internal DiagnosticsSettingsPanel(DiagnosticBaseline? reference = null)
    {
        baseline = reference ?? HubIntegrityDiagnostics.OriginalPs5;
        Name = "DiagnosticsSettingsPanel";
        RightToLeft = RightToLeft.Yes;
        BackColor = Color.FromArgb(22, 30, 43);
        ForeColor = Color.White;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4,
            Padding = new Padding(6), BackColor = BackColor };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 59));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        var title = new Label
        {
            Text = "تشخيص ملفات PS5 | قراءة فقط\nيقارن الملفات بالإصدار الرسمي المعروف " + baseline.Version + " ولا يختبر تشغيل الألعاب.",
            Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11F, FontStyle.Bold), ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleRight
        };
        layout.Controls.Add(title, 0, 0); layout.SetColumnSpan(title, 3);
        layout.Controls.Add(folder, 0, 1); layout.Controls.Add(choose, 1, 1); layout.Controls.Add(scan, 2, 1);
        layout.Controls.Add(report, 0, 2); layout.SetColumnSpan(report, 3);
        layout.Controls.Add(copy, 2, 3); Controls.Add(layout);
        report.Text = "اختر مجلد ملفات الإصدار الأصلي، ثم فحص الملفات. لا رفع للمعلومات أو تعديل للملفات.";
        choose.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "اختر مجلد ملفات برنامج PS5", UseDescriptionForTitle = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) SelectFolder(dialog.SelectedPath);
        };
        scan.Click += async (_, _) => await ScanSelectedAsync();
        copy.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(report.Text)) return;
            try { Clipboard.SetText(report.Text); }
            catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(this, "تعذّر النسخ حالياً."); }
        };
    }

    internal string ReportText => report.Text;
    internal bool IsReportReadOnly => report.ReadOnly && folder.ReadOnly;
    internal bool CopyEnabled => copy.Enabled;
    internal void SelectFolder(string path)
    {
        if (busy) return;
        folder.Text = path;
        scan.Enabled = !string.IsNullOrWhiteSpace(path);
        copy.Enabled = false;
        report.Clear();
    }

    // Same path wired to the Settings scan button and to the isolated UI test.
    internal async Task<DiagnosticResult[]> ScanSelectedAsync()
    {
        if (busy || string.IsNullOrWhiteSpace(folder.Text)) return Array.Empty<DiagnosticResult>();
        busy = true;
        scan.Enabled = choose.Enabled = copy.Enabled = false;
        var path = folder.Text;
        report.Text = "جاري الفحص...";
        try
        {
            var rows = await Task.Run(() => baseline.Files.Select(item => HubIntegrityDiagnostics.Scan(path, item)).ToArray());
            if (!IsDisposed && !Disposing)
            {
                var text = new StringBuilder().AppendLine("PS5 Windows Hub | baseline " + baseline.Version)
                    .AppendLine("READ ONLY | Not a game compatibility or repair test.").AppendLine();
                foreach (var row in rows) text.AppendLine(row.Name + " | " + row.Status).AppendLine(row.Detail).AppendLine();
                text.AppendLine(rows.All(r => r.Status == "EXACT")
                    ? "الملفات تطابق المرجع."
                    : "بعض الملفات مختلفة أو مفقودة أو غير متاحة؛ هذا لا يثبت وجود تلف.");
                report.Text = text.ToString();
                copy.Enabled = true;
            }
            return rows;
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing) report.Text = "تعذّر إكمال الفحص: " + ex.GetType().Name;
            return Array.Empty<DiagnosticResult>();
        }
        finally
        {
            busy = false;
            if (!IsDisposed && !Disposing) scan.Enabled = choose.Enabled = true;
        }
    }
}

internal static class DiagnosticsSettingsQa
{
    internal static int Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "ps5-settings-diagnostic-qa-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var bytes = Encoding.UTF8.GetBytes("authenticated-fixture");
        var target = Path.Combine(root, "fixture.exe");
        var settings = Path.Combine(root, "test-settings.json");
        var before = Convert.ToHexString(SHA256.HashData(bytes));
        var item = new DiagnosticFile("fixture.exe", bytes.Length, before.ToLowerInvariant());
        var assertions = 0;
        void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("QA invariant failed: " + name);
            assertions++;
        }
        try
        {
            Require(HubIntegrityDiagnostics.Scan(root, item).Status == "MISSING", "missing");
            File.WriteAllBytes(target, bytes);
            Require(HubIntegrityDiagnostics.Scan(root, item).Status == "EXACT", "exact");
            Require(HubIntegrityDiagnostics.Scan(root, item with { Sha256 = new string('0', 64) }).Status == "DIFFERENT", "hash mismatch");
            Require(HubIntegrityDiagnostics.Scan(root, item with { Bytes = 1 }).Status == "DIFFERENT", "size mismatch");
            Require(HubIntegrityDiagnostics.Scan(root, item with { Name = "../outside.exe" }).Status == "REJECTED", "traversal rejected");
            Require(HubIntegrityDiagnostics.Scan(@"\\example.invalid\share", item).Status == "REJECTED", "network rejected");
            using var panel = new DiagnosticsSettingsPanel(new DiagnosticBaseline("QA fixture", new[]{item}));
            using var form = new MainForm(settings, panel);
            form.CreateControl();
            var tab = form.Controls.Find("SettingsPage", true).OfType<TabPage>().Single();
            Require(tab.Controls.Contains(panel), "actual Settings page contains diagnostics");
            Require(tab.Text == "الإعدادات", "Arabic Settings caption");
            Require(panel.IsReportReadOnly, "report and selected path read-only");
            ((TabControl)tab.Parent!).SelectedTab = tab;
            panel.SelectFolder(root);
            var task = panel.ScanSelectedAsync();
            var limit = Stopwatch.StartNew();
            while (!task.IsCompleted && limit.Elapsed < TimeSpan.FromSeconds(30))
            { Application.DoEvents(); Thread.Sleep(10); }
            Require(task.IsCompletedSuccessfully, "actual UI scan completion");
            var rows = task.GetAwaiter().GetResult();
            Require(rows.Length == 1 && rows[0].Status == "EXACT", "actual Settings scan result");
            Require(panel.ReportText.Contains("fixture.exe | EXACT", StringComparison.Ordinal), "report renders actual result");
            Require(panel.CopyEnabled, "copy enabled after successful scan");
            Require(File.ReadAllBytes(target).SequenceEqual(bytes), "fixture remains unchanged");
            Require(Path.GetFullPath(HubSettingsStore.SettingsPath).Contains("PS5WindowsHubDiagnosticsPreview", StringComparison.OrdinalIgnoreCase), "preview storage separate");
            Require(form.Text.Contains("نسخة اختبار مستقلة", StringComparison.Ordinal), "preview label");
            Require(form.DiagnosticPreviewSafe, "original update and launch actions disabled");
            Console.WriteLine("PS5_SETTINGS_DIAGNOSTICS_ASSERTIONS=" + assertions);
            Console.WriteLine("NO_SHOW_NO_NETWORK_NO_INSTALL_NO_PUBLICATION");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        finally
        {
            // Only the two named files explicitly created by this isolated test are removed.
            if (File.Exists(target)) File.Delete(target);
            if (File.Exists(settings)) File.Delete(settings);
            if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
        }
    }
}
