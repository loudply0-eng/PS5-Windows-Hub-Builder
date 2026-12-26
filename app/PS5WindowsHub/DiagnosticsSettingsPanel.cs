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

// WinForms' native disabled rendering can make Arabic captions unreadable on dark backgrounds.
internal sealed class PreviewReadableButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled) { base.OnPaint(e); return; }
        e.Graphics.Clear(Color.FromArgb(45, 59, 78));
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
            Color.FromArgb(206, 220, 237), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPrefix);
    }
}

internal sealed class DiagnosticsSettingsPanel : UserControl
{
    private readonly DiagnosticBaseline baseline;
    private readonly TextBox folder = new() { Name = "DiagnosticFolder", ReadOnly = true, Dock = DockStyle.Fill, RightToLeft = RightToLeft.No, Font = new Font("Segoe UI", 11F), BackColor = Color.White, ForeColor = Color.FromArgb(28, 43, 63), Margin = new Padding(3), BorderStyle = BorderStyle.FixedSingle };
    private readonly TextBox report = new()
    {
        Name = "DiagnosticReport", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11F), WordWrap = true, BackColor = Color.White,
        ForeColor = Color.FromArgb(28, 43, 63), RightToLeft = RightToLeft.No
    };
    private readonly PreviewReadableButton choose = new() { Name = "DiagnosticChoose", Text = "١. اختيار مجلد البرنامج", Dock = DockStyle.Fill };
    private readonly PreviewReadableButton scan = new() { Name = "DiagnosticScan", Text = "٢. فحص الملفات", Dock = DockStyle.Fill, Enabled = false };
    private readonly PreviewReadableButton copy = new() { Name = "DiagnosticCopy", Text = "٣. نسخ التقرير", Dock = DockStyle.Fill, Enabled = false };
    private bool busy;

    internal DiagnosticsSettingsPanel(DiagnosticBaseline? reference = null)
    {
        baseline = reference ?? HubIntegrityDiagnostics.OriginalPs5;
        Name = "DiagnosticsSettingsPanel";
        RightToLeft = RightToLeft.Yes;
        BackColor = Color.FromArgb(22, 30, 43);
        ForeColor = Color.White;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4,
            Padding = new Padding(8), BackColor = BackColor };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var title = new Label
        {
            Name = "DiagnosticTitle", Text = "تشخيص ملفات PS5 | قراءة فقط\nيقارن الملفات بالإصدار الرسمي المعروف " + baseline.Version + " ولا يختبر تشغيل الألعاب.",
            Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11F, FontStyle.Bold), ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleRight, Margin = new Padding(3, 0, 3, 4)
        };
        layout.Controls.Add(title, 0, 0); layout.SetColumnSpan(title, 3);
        layout.Controls.Add(folder, 0, 1); layout.SetColumnSpan(folder, 3);
        foreach (var button in new Button[] { choose, scan, copy })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(105, 154, 207);
            button.BackColor = Color.FromArgb(30, 82, 145);
            button.ForeColor = Color.White;
            button.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            button.RightToLeft = RightToLeft.Yes;
            button.TextAlign = ContentAlignment.MiddleCenter;
            button.MinimumSize = new Size(0, 38);
            button.Margin = new Padding(4);
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
        }
        // Distinct action hierarchy: selection and copy secondary; the actual scan is the primary action.
        choose.BackColor = Color.FromArgb(43, 62, 89);
        choose.FlatAppearance.MouseOverBackColor = Color.FromArgb(58, 84, 121);
        scan.BackColor = Color.FromArgb(26, 92, 175);
        scan.FlatAppearance.MouseOverBackColor = Color.FromArgb(37, 115, 208);
        copy.BackColor = Color.FromArgb(43, 62, 89);
        copy.FlatAppearance.MouseOverBackColor = Color.FromArgb(58, 84, 121);
        layout.Controls.Add(choose, 0, 2); layout.Controls.Add(scan, 1, 2); layout.Controls.Add(copy, 2, 2);
        layout.Controls.Add(report, 0, 3); layout.SetColumnSpan(report, 3);
        Controls.Add(layout);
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
        report.Text = "تم اختيار المجلد. اضغط فحص الملفات للبدء.";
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
                var text = new StringBuilder().AppendLine("PS5 Windows Hub | " + baseline.Version)
                    .AppendLine($"الملفات المطابقة: {rows.Count(r => r.Status == "EXACT")} / {rows.Length}")
                    .AppendLine("قراءة فقط — ليس اختبار تشغيل ألعاب أو إصلاح.").AppendLine();
                foreach (var row in rows)
                {
                    var localized = row.Status switch
                    {
                        "EXACT" => "مطابق", "DIFFERENT" => "مختلف", "MISSING" => "مفقود",
                        "REJECTED" => "مرفوض", _ => "غير متاح"
                    };
                    text.AppendLine(row.Name + " | " + row.Status + " — " + localized).AppendLine(row.Detail).AppendLine();
                }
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
        var logFixture = Path.Combine(root, "fixture.log");
        var oversized = Path.Combine(root, "oversized.log");
        var invalidText = Path.Combine(root, "invalid.txt");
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
            Require(tab.Controls.Find("DiagnosticsSettingsPanel", true).Single() == panel, "actual Settings page contains diagnostics");
            Require(tab.Text == "الإعدادات", "Arabic Settings caption");
            var previewTabs = (TabControl)tab.Parent!;
            Require(previewTabs.TabPages.Count == 2 && !previewTabs.TabPages.Cast<TabPage>()
                .Any(p => p.Text.Contains("ELF", StringComparison.OrdinalIgnoreCase)), "legacy ELF tab not exposed");
            Require(previewTabs.SelectedTab == tab, "Settings initially selected");
            var gamesPage = previewTabs.TabPages.Cast<TabPage>().Single(p => p.Name == "PreviewGamesPage");
            Require(gamesPage.Text.Contains("غير متاحة") && gamesPage.Controls.Find("PreviewGamesTitle", true).Length == 1
                && gamesPage.Controls.Cast<Control>().SelectMany(c => c.Controls.Cast<Control>()).All(c => c is not Button),
                "games placeholder clearly unavailable, no launch controls");
            Require(panel.IsReportReadOnly, "report and selected path read-only");
            var chooseAction = panel.Controls.Find("DiagnosticChoose", true).OfType<Button>().Single();
            var scanAction = panel.Controls.Find("DiagnosticScan", true).OfType<Button>().Single();
            var copyAction = panel.Controls.Find("DiagnosticCopy", true).OfType<Button>().Single();
            Require(chooseAction.Enabled && !scanAction.Enabled && !copyAction.Enabled &&
                chooseAction.BackColor == copyAction.BackColor && scanAction.BackColor != chooseAction.BackColor,
                "initial action status and primary/secondary hierarchy");
            ((TabControl)tab.Parent!).SelectedTab = tab;
            panel.SelectFolder(root);
            Require(scanAction.Enabled && !copyAction.Enabled && panel.ReportText.Contains("تم اختيار المجلد"), "selection enables scan, not stale report copy");
            var task = panel.ScanSelectedAsync();
            var limit = Stopwatch.StartNew();
            while (!task.IsCompleted && limit.Elapsed < TimeSpan.FromSeconds(30))
            { Application.DoEvents(); Thread.Sleep(10); }
            Require(task.IsCompletedSuccessfully, "actual UI scan completion");
            var rows = task.GetAwaiter().GetResult();
            Require(rows.Length == 1 && rows[0].Status == "EXACT", "actual Settings scan result");
            Require(panel.ReportText.Contains("fixture.exe | EXACT", StringComparison.Ordinal) && panel.ReportText.Contains("الملفات المطابقة: 1 / 1"), "report renders actual localized summary and result");
            Require(panel.CopyEnabled, "copy enabled after successful scan");
            Require(File.ReadAllBytes(target).SequenceEqual(bytes), "fixture remains unchanged");
            Require(Path.GetFullPath(HubSettingsStore.SettingsPath).Contains("PS5WindowsHubDiagnosticsPreview", StringComparison.OrdinalIgnoreCase), "preview storage separate");
            Require(form.Text.Contains("نسخة اختبار مستقلة", StringComparison.Ordinal), "preview label");
            Require(form.DiagnosticPreviewSafe, "original update and launch actions disabled");
            var logPanel = tab.Controls.Find("GameLogSettingsPanel", true).OfType<GameLogSettingsPanel>().Single();
            var views = tab.Controls.Find("DiagnosticViews", true).OfType<TabControl>().Single();
            var gameLogView = views.TabPages.Cast<TabPage>().Single(p => p.Name == "GameLogView");
            Require(views.TabPages.Count == 2 && gameLogView.Text == "تحليل سجل اللعبة" &&
                gameLogView.Controls.Contains(logPanel), "log analysis integrated inside actual Settings");
            Require(logPanel.IsReadOnly && !logPanel.CopyEnabled, "log input/report read-only, empty copy disabled");
            var logText = "Engine started\nVK_ERROR_DEVICE_LOST\nexit code 1\naccess violation\nVulkan initialization failed\n";
            File.WriteAllText(logFixture, logText);
            var expectedLogBytes = File.ReadAllBytes(logFixture);
            var finding = GameLogAnalyzer.Analyze(logText);
            Require(finding.Category == "GRAPHICS" && finding.Evidence.Count == 2 && finding.Evidence[0].Line == 2 &&
                finding.Evidence[0].Text == "VK_ERROR_DEVICE_LOST", "first actionable error, exact line, generic exit and later category not mistaken for cause");
            Require(GameLogAnalyzer.Analyze("exit code 1\naccess violation").Category == "MEMORY", "generic exit not chosen ahead of memory error");
            Require(GameLogAnalyzer.Analyze("failed to load library").Category == "DEPENDENCY", "dependency category");
            Require(GameLogAnalyzer.Analyze("unsupported file format").Category == "FORMAT", "format category");
            Require(GameLogAnalyzer.Analyze("unimplemented syscall").Category == "CAPABILITY", "capability category");
            Require(GameLogAnalyzer.Analyze("no access violation\nERROR final status\nexit code 1").Category == "UNKNOWN", "negated signal and generic exit remain unknown");
            Require(GameLogAnalyzer.Analyze("engine start").Evidence.Count == 0, "no invented evidence for clean log");
            var longLine = "access violation " + new string('a', 500);
            Require(GameLogAnalyzer.Analyze(longLine).Evidence.Single().Text.Contains("[مقتطع]"), "bounded evidence line");
            Require(GameLogAnalyzer.Analyze(string.Join("\n", Enumerable.Repeat("access violation", 10))).Evidence.Count == 3, "bounded evidence count");
            File.WriteAllBytes(oversized, new byte[GameLogAnalyzer.MaximumBytes + 1]);
            File.WriteAllBytes(invalidText, new byte[] { 0, 1, 2, 3 });
            bool Rejects(string path)
            {
                try { GameLogAnalyzer.AnalyzeFile(path); return false; }
                catch (InvalidDataException) { return true; }
            }
            Require(Rejects(oversized), "oversized file rejected");
            Require(Rejects(invalidText), "binary/nontext rejected");
            Require(Rejects(target), "executable extension rejected");
            Require(Rejects(@"\\example.invalid\share\game.log"), "network path rejected");
            views.SelectedTab = gameLogView;
            logPanel.SelectLog(logFixture);
            var logTask = logPanel.AnalyzeSelectedAsync();
            limit.Restart();
            while (!logTask.IsCompleted && limit.Elapsed < TimeSpan.FromSeconds(30))
            { Application.DoEvents(); Thread.Sleep(10); }
            Require(logTask.IsCompletedSuccessfully && logTask.GetAwaiter().GetResult()?.Category == "GRAPHICS", "actual Settings log scan completion");
            Require(logPanel.CopyEnabled && logPanel.ReportText.Contains("VK_ERROR_DEVICE_LOST") &&
                logPanel.ReportText.Contains("سطر 2:") && logPanel.ReportText.Contains("السبب النهائي غير مثبت"), "localized report with exact evidence and uncertainty");
            Require(File.ReadAllBytes(logFixture).SequenceEqual(expectedLogBytes), "user-selected synthetic log unchanged");
            views.SelectedIndex = 0;
            // Exercise the actual nested Settings layout at minimum, regular and large window sizes.
            var sizes = new[] { form.MinimumSize, new Size(1060,760), new Size(1440,900) };
            foreach (var size in sizes)
            {
                form.Size = size;
                void LayoutTree(Control parent)
                {
                    _ = parent.Handle; // Create actual native controls without showing the form.
                    parent.PerformLayout();
                    foreach (Control child in parent.Controls) LayoutTree(child);
                }
                LayoutTree(form);
                LayoutTree(form);
                var heading = form.Controls.Find("PreviewHeading", true).OfType<Label>().Single();
                var subtitle = form.Controls.Find("PreviewSubtitle", true).OfType<Label>().Single();
                var notice = form.Controls.Find("PreviewUpdateNotice", true).OfType<Label>().Single();
                var title = panel.Controls.Find("DiagnosticTitle", true).OfType<Label>().Single();
                bool Fits(Label label) => TextRenderer.MeasureText(label.Text, label.Font,
                    new Size(Math.Max(1, label.ClientSize.Width - label.Padding.Horizontal), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPrefix)
                    .Height <= label.ClientSize.Height - label.Padding.Vertical;
                foreach (var label in new[] { heading, subtitle, notice, title })
                    Console.WriteLine("LAYOUT_LABEL=" + label.Name + " SIZE=" + label.ClientSize + " PREFERRED=" +
                        TextRenderer.MeasureText(label.Text, label.Font,
                            new Size(Math.Max(1, label.ClientSize.Width - label.Padding.Horizontal), int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPrefix)
                        + " FITS=" + Fits(label));
                Require(Fits(heading) && Fits(subtitle) && Fits(notice) && Fits(title), "heading/status/diagnostics labels fit " + size);
                var actionButtons = new[] { "DiagnosticChoose", "DiagnosticScan", "DiagnosticCopy" }
                    .Select(n => panel.Controls.Find(n, true).OfType<Button>().Single()).ToArray();
                Require(actionButtons.All(b => b.Height >= 36 &&
                    TextRenderer.MeasureText(b.Text, b.Font, new Size(Math.Max(1,b.ClientSize.Width-10), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft).Height <= b.ClientSize.Height - 6),
                    "all three action captions fit at " + size);
                var reportBox = panel.Controls.Find("DiagnosticReport", true).OfType<TextBox>().Single();
                Require(reportBox.Height >= 90 && ((TabControl)tab.Parent!).ItemSize.Height >= 32,
                    "report and tab header usable at " + size);
                Console.WriteLine("LAYOUT_SIZE=" + size + " BUTTONS=" + string.Join(",", actionButtons.Select(b=>b.Height)) + " REPORT_HEIGHT=" + reportBox.Height);
                views.SelectedTab = gameLogView;
                LayoutTree(form);
                LayoutTree(form);
                var logTitle = logPanel.Controls.Find("GameLogTitle", true).OfType<Label>().Single();
                var logButtons = new[] { "GameLogChoose", "GameLogAnalyze", "GameLogCopy" }
                    .Select(n => logPanel.Controls.Find(n, true).OfType<Button>().Single()).ToArray();
                Require(Fits(logTitle) && logButtons.All(b => b.Height >= 36 &&
                    TextRenderer.MeasureText(b.Text, b.Font, new Size(Math.Max(1,b.ClientSize.Width-10), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft).Height <= b.ClientSize.Height-6), "log title/actions fit at " + size);
                var logReport = logPanel.Controls.Find("GameLogReport", true).OfType<TextBox>().Single();
                Require(logReport.Height >= 90, "log report usable at " + size);
                Console.WriteLine("LOG_LAYOUT_SIZE=" + size + " BUTTONS=" + string.Join(",", logButtons.Select(b=>b.Height)) + " REPORT_HEIGHT=" + logReport.Height);
                views.SelectedIndex = 0;
            }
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
            foreach (var file in new[] { logFixture, oversized, invalidText }) if (File.Exists(file)) File.Delete(file);
            if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
        }
    }
}
