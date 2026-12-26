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
        e.Graphics.Clear(PreviewTheme.DisabledSurface);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
            PreviewTheme.DisabledText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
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
        BackColor = PreviewTheme.Surface;
        ForeColor = PreviewTheme.Text;
        var card = PreviewTheme.DiagnosticCard("DiagnosticTitle", "سلامة ملفات البرنامج", "DiagnosticSubtitle",
            "مقارنة بالبصمة والحجم للإصدار المعروف " + baseline.Version + " — لا يختبر تشغيل الألعاب.",
            "مجلد النسخة المراد فحصها", "نتيجة الفحص", folder, report, choose, scan, copy);
        Controls.Add(card);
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
            var tab = form.Controls.Find("SettingsPage", true).OfType<Panel>().Single();
            Require(tab.Controls.Find("DiagnosticsSettingsPanel", true).Single() == panel, "actual Settings page contains diagnostics");
            var sidebar = form.Controls.Find("PreviewSidebar", true).OfType<TableLayoutPanel>().Single();
            Require(sidebar.Controls.Find("SettingsCaption", true).OfType<Label>().Single().Text == "الإعدادات", "Arabic Settings caption");
            var sidebarButtons = sidebar.Controls.OfType<Button>().ToArray();
            Require(sidebarButtons.Length == 3 && !sidebarButtons.Any(b => b.Text.Contains("ELF", StringComparison.OrdinalIgnoreCase)), "legacy ELF tab not exposed");
            Require(form.SelectedPreviewView == "Integrity", "Settings initially selected");
            var gamesPage = tab.Controls.Find("PreviewGamesPage", true).OfType<Panel>().Single();
            Require(sidebarButtons.Single(b => b.Name == "NavGames").Text.Contains("غير متاحة") &&
                gamesPage.Controls.Find("PreviewGamesTitle", true).Length == 1 &&
                gamesPage.Controls.Cast<Control>().SelectMany(c => c.Controls.Cast<Control>()).All(c => c is not Button),
                "games placeholder clearly unavailable, no launch controls");
            Require(panel.IsReportReadOnly, "report and selected path read-only");
            var chooseAction = panel.Controls.Find("DiagnosticChoose", true).OfType<Button>().Single();
            var scanAction = panel.Controls.Find("DiagnosticScan", true).OfType<Button>().Single();
            var copyAction = panel.Controls.Find("DiagnosticCopy", true).OfType<Button>().Single();
            Require(chooseAction.Enabled && !scanAction.Enabled && !copyAction.Enabled &&
                chooseAction.BackColor == copyAction.BackColor && scanAction.BackColor != chooseAction.BackColor,
                "initial action status and primary/secondary hierarchy");
            form.SelectPreviewView("Integrity");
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
            Require(sidebarButtons.Single(b => b.Name == "NavGameLog").Text == "تحليل سجل اللعبة" &&
                tab.Controls.Contains(logPanel), "log analysis integrated inside actual Settings");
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
            form.SelectPreviewView("GameLog");
            logPanel.SelectLog(logFixture);
            var logTask = logPanel.AnalyzeSelectedAsync();
            limit.Restart();
            while (!logTask.IsCompleted && limit.Elapsed < TimeSpan.FromSeconds(30))
            { Application.DoEvents(); Thread.Sleep(10); }
            Require(logTask.IsCompletedSuccessfully && logTask.GetAwaiter().GetResult()?.Category == "GRAPHICS", "actual Settings log scan completion");
            Require(logPanel.CopyEnabled && logPanel.ReportText.Contains("VK_ERROR_DEVICE_LOST") &&
                logPanel.ReportText.Contains("سطر 2:") && logPanel.ReportText.Contains("السبب النهائي غير مثبت"), "localized report with exact evidence and uncertainty");
            Require(File.ReadAllBytes(logFixture).SequenceEqual(expectedLogBytes), "user-selected synthetic log unchanged");
            form.SelectPreviewView("Integrity");
            Require(PreviewTheme.Contrast(PreviewTheme.Text, PreviewTheme.Surface) >= 4.5 &&
                PreviewTheme.Contrast(PreviewTheme.Muted, PreviewTheme.Surface) >= 4.5 &&
                PreviewTheme.Contrast(PreviewTheme.Text, PreviewTheme.Primary) >= 4.5 &&
                PreviewTheme.Contrast(PreviewTheme.Text, PreviewTheme.Field) >= 4.5 &&
                PreviewTheme.Contrast(PreviewTheme.DisabledText, PreviewTheme.DisabledSurface) >= 4.5 &&
                PreviewTheme.Contrast(PreviewTheme.BadgeText, PreviewTheme.BadgeSurface) >= 4.5,
                "WCAG AA contrast for key text and surfaces");
            Require(form.SelectedPreviewView == "Integrity" && sidebarButtons.Single(b => b.Name == "NavIntegrity").BackColor == PreviewTheme.ActiveNav, "active navigation state");
            form.SelectPreviewView("Games");
            Require(form.SelectedPreviewView == "Games" && tab.Controls.GetChildIndex(gamesPage) == 0, "games explanatory panel selected, no launch");
            form.SelectPreviewView("Integrity");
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
                var detail = panel.Controls.Find("DiagnosticSubtitle", true).OfType<Label>().Single();
                var badge = form.Controls.Find("PreviewBadge", true).OfType<Label>().Single();
                Require(Fits(heading) && Fits(subtitle) && Fits(notice) && Fits(title) && Fits(detail) && Fits(badge), "heading/status/diagnostics labels fit " + size);
                Require(sidebarButtons.All(b => b.Height >= 40 &&
                    TextRenderer.MeasureText(b.Text, b.Font, new Size(Math.Max(1,b.ClientSize.Width-b.Padding.Horizontal-6), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft).Height <= b.ClientSize.Height-6)
                    && Fits(sidebar.Controls.Find("SettingsCaption", true).OfType<Label>().Single()),
                    "sidebar captions fit " + size);
                Require(sidebar.Width >= 160 && tab.Width >= 500 && sidebar.Bounds.Right <= tab.Bounds.Left ||
                    sidebar.Width >= 160 && tab.Width >= 500 && tab.Bounds.Right <= sidebar.Bounds.Left,
                    "sidebar and content do not overlap " + size);
                var actionButtons = new[] { "DiagnosticChoose", "DiagnosticScan", "DiagnosticCopy" }
                    .Select(n => panel.Controls.Find(n, true).OfType<Button>().Single()).ToArray();
                Require(actionButtons.All(b => b.Height >= 36 &&
                    TextRenderer.MeasureText(b.Text, b.Font, new Size(Math.Max(1,b.ClientSize.Width-10), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft).Height <= b.ClientSize.Height - 6),
                    "all three action captions fit at " + size);
                var reportBox = panel.Controls.Find("DiagnosticReport", true).OfType<TextBox>().Single();
                Require(reportBox.Height >= 90 && reportBox.BackColor == PreviewTheme.Field,
                    "report and tab header usable at " + size);
                Console.WriteLine("LAYOUT_SIZE=" + size + " BUTTONS=" + string.Join(",", actionButtons.Select(b=>b.Height)) + " REPORT_HEIGHT=" + reportBox.Height);
                form.SelectPreviewView("GameLog");
                LayoutTree(form);
                LayoutTree(form);
                var logTitle = logPanel.Controls.Find("GameLogTitle", true).OfType<Label>().Single();
                var logButtons = new[] { "GameLogChoose", "GameLogAnalyze", "GameLogCopy" }
                    .Select(n => logPanel.Controls.Find(n, true).OfType<Button>().Single()).ToArray();
                var logDetail = logPanel.Controls.Find("GameLogSubtitle", true).OfType<Label>().Single();
                Require(Fits(logTitle) && Fits(logDetail) && form.SelectedPreviewView == "GameLog" && tab.Controls.GetChildIndex(logPanel) == 0 && logButtons.All(b => b.Height >= 36 &&
                    TextRenderer.MeasureText(b.Text, b.Font, new Size(Math.Max(1,b.ClientSize.Width-10), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft).Height <= b.ClientSize.Height-6), "log title/actions fit at " + size);
                var logReport = logPanel.Controls.Find("GameLogReport", true).OfType<TextBox>().Single();
                Require(logReport.Height >= 90, "log report usable at " + size);
                Console.WriteLine("LOG_LAYOUT_SIZE=" + size + " BUTTONS=" + string.Join(",", logButtons.Select(b=>b.Height)) + " REPORT_HEIGHT=" + logReport.Height);
                form.SelectPreviewView("Integrity");
            }
            // Exercise the real Sandbox hub pages with synthetic local inputs; never launch fixture bytes.
            var runtimeRoot = Path.Combine(root,"engine");
            var gamesRoot = Path.Combine(root,"games");
            var engineFile = Path.Combine(runtimeRoot,KytyEngineLauncher.EmulatorExecutableName);
            var inventoryPath = Path.Combine(root,"engine-inventory.json");
            var gameFile = Path.Combine(gamesRoot,"synthetic.elf");
            Directory.CreateDirectory(runtimeRoot); Directory.CreateDirectory(gamesRoot);
            try
            {
                var fakeEngine = Encoding.UTF8.GetBytes("synthetic process-path fixture, DO NOT EXECUTE");
                File.WriteAllBytes(engineFile,fakeEngine);
                File.WriteAllText(gameFile,"synthetic input path fixture, not a game");
                var inventory = new QaInventory(new[]{new QaFile(KytyEngineLauncher.EmulatorExecutableName,
                    fakeEngine.LongLength, Convert.ToHexString(SHA256.HashData(fakeEngine)).ToLowerInvariant())});
                File.WriteAllBytes(inventoryPath,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(inventory));
                var cfg = new SandboxRuntimeConfig(runtimeRoot,inventoryPath,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(inventoryPath))).ToLowerInvariant(),gamesRoot);
                Require(SandboxRuntimeGuard.VerifyEngine(cfg).Count == 1, "full runtime inventory verified");
                var launchInfo = SandboxRuntimeGuard.PrepareLaunch(cfg,gameFile);
                Require(launchInfo.FileName == engineFile && launchInfo.ArgumentList.SequenceEqual(new[]{"--game",gameFile})
                    && !launchInfo.UseShellExecute, "real Kyty launch route validated; synthetic fixture never executed");
                bool Denied(Action operation)
                {
                    try { operation(); return false; }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or CryptographicException or UnauthorizedAccessException) { return true; }
                }
                Require(Denied(()=>SandboxRuntimeGuard.VerifyEngine(cfg with { InventorySha = new string('0',64) })), "wrong inventory pin rejected");
                Require(Denied(()=>SandboxRuntimeGuard.ValidateGame(cfg,target)), "game outside approved root rejected");
                File.AppendAllText(engineFile,"tampered");
                Require(Denied(()=>SandboxRuntimeGuard.VerifyEngine(cfg)), "tampered runtime rejected");
                File.WriteAllBytes(engineFile,fakeEngine);
                var extra = Path.Combine(runtimeRoot,"unexpected.dll");
                File.WriteAllText(extra,"synthetic");
                Require(Denied(()=>SandboxRuntimeGuard.VerifyEngine(cfg)), "unexpected runtime file rejected");
                File.Delete(extra);
                using var fullForm = new MainForm(settings,sandboxConfig:cfg);
                var fullLibrary = fullForm.Controls.Find("SandboxGamesPage",true).OfType<SandboxGamesPage>().Single();
                Require(fullForm.SelectedPreviewView == "Games" && fullLibrary.LibraryCount == 0 && !fullLibrary.LaunchEnabled,
                    "actual alternate Sandbox entrypoint, no unverified launch");
                fullLibrary.Import(gameFile);
                fullLibrary.Import(gameFile);
                Require(fullLibrary.LibraryCount == 1 && !fullLibrary.LaunchEnabled, "real library import deduplicates, launch gated");
                var engineTask = fullLibrary.CheckEngineAsync();
                limit.Restart();
                while (!engineTask.IsCompleted && limit.Elapsed < TimeSpan.FromSeconds(30)) { Application.DoEvents(); Thread.Sleep(10); }
                Require(engineTask.IsCompletedSuccessfully && engineTask.GetAwaiter().GetResult() && fullLibrary.LaunchEnabled,
                    "actual library UI readiness enables only verified launch route");
                fullLibrary.RemoveSelected();
                Require(fullLibrary.LibraryCount == 0 && !fullLibrary.LaunchEnabled && File.Exists(gameFile), "remove library reference only, never deletes file");
                fullForm.SelectPreviewView("Update");
                var updatePage = fullForm.Controls.Find("SandboxUpdatePage",true).OfType<SandboxUpdatePage>().Single();
                Require(updatePage.RunCheck().Version == "0.1.2" && updatePage.ReportText.Contains("لا تنزيل رسمي ولا تثبيت"), "actual test feed verifies local signed synthetic payload, no install");
                var feed = SandboxUpdateTest.CreateFixture();
                Require(Denied(()=>SandboxUpdateTest.Check(feed.manifest,feed.signature,feed.publicKey,new byte[]{1,2},"0.1.1")),
                    "test feed rejects altered package");
                Require(Denied(()=>SandboxUpdateTest.Check(feed.manifest,feed.signature,UpdateTrust.PublicKeyBase64,feed.package,"0.1.1")),
                    "test feed rejects production signing identity");
                Require(Denied(()=>SandboxUpdateTest.Check(feed.manifest,feed.signature,feed.publicKey,feed.package,"0.1.3")),
                    "test feed rejects rollback");
                Require(fullForm.DiagnosticPreviewSafe && SandboxRuntimeConfig.Parse(Array.Empty<string>()) is null,
                    "production updater still disabled; no runtime by default");

                // Existing generic opaque tests use invented fields, never original values.
                assertions += HubStateOpaquePreflightQa.RunSynthetic();
                var observedTypesFixture=new Dictionary<string,object>(StringComparer.Ordinal)
                {
                    ["EngineMode"]=0,["Fullscreen"]=false,["GuestLog"]=false,["HubEveryVblank"]=false,
                    ["IntelCompatibility"]=false,["KytyDirectory"]="synthetic-only",["LastSelectedGame"]="",
                    ["LibraryGames"]=Array.Empty<object>(),["Profiles"]=Array.Empty<object>(),["RefreshRate"]=0,
                    ["RelaxedShaders"]=false,["ScanRoots"]=Array.Empty<object>(),["SchemaVersion"]=0,
                    ["ShaderCache"]=false,["ShaderValidation"]=false,["ShowFpsOverlay"]=false,
                    ["SystemLanguage"]=0,["VulkanValidation"]=false
                };
                byte[] StateBytes(Dictionary<string,object> d)=>System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(d);
                string StateSha(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
                var fresh=StateBytes(observedTypesFixture);
                var freshCopy=fresh.ToArray();
                var measured=Original016MeasuredShape.Check(HubStateOpaquePreflight.Inspect(fresh));
                Require(measured.KnownFieldsMatch && measured.RequiredFieldsMatched==18 && measured.MatchesFreshObservedShape
                    && !measured.CollectionElementSchemaKnown && !measured.MigrationProven,"exact 18 observed field names/types using invented values only");
                var missingFixture=new Dictionary<string,object>(observedTypesFixture);
                missingFixture.Remove("EngineMode");
                var absent=Original016MeasuredShape.Check(HubStateOpaquePreflight.Inspect(StateBytes(missingFixture)));
                Require(!absent.KnownFieldsMatch && absent.Missing.SequenceEqual(new[]{"EngineMode"}),"required observed field missing rejected");
                var wrongFixture=new Dictionary<string,object>(observedTypesFixture) {["SchemaVersion"]="invented-wrong-type"};
                var wrongShape=Original016MeasuredShape.Check(HubStateOpaquePreflight.Inspect(StateBytes(wrongFixture)));
                Require(!wrongShape.KnownFieldsMatch && wrongShape.WrongType.SequenceEqual(new[]{"SchemaVersion"}),"wrong type of observed field rejected");
                var unknownFixture=new Dictionary<string,object>(observedTypesFixture) {
                    ["FutureUnknown"]="UnknownValueMarkerABC",
                    ["Profiles"]=new object[]{new Dictionary<string,object>{{"FutureField",true}}}
                };
                var unknownBytes=StateBytes(unknownFixture);
                var unknownShape=Original016MeasuredShape.Check(HubStateOpaquePreflight.Inspect(unknownBytes));
                Require(unknownShape.KnownFieldsMatch && !unknownShape.MatchesFreshObservedShape &&
                    unknownShape.UnreviewedShapes.Any(x=>x.Path=="$.FutureUnknown") &&
                    unknownShape.UnreviewedShapes.Any(x=>x.Path=="$.Profiles[].FutureField"),
                    "additional fields/array item schema explicitly unreviewed instead of inventing mappings");
                Require(HubStateOpaquePreflight.CheckOpaquePreservation(unknownBytes,unknownBytes.ToArray(),StateSha(unknownBytes)).BytePreserved,
                    "unknown extra fields and item bytes preserved exactly");
                var alteredUnknown=StateBytes(new Dictionary<string,object>(unknownFixture) {["FutureUnknown"]="different"});
                Require(!HubStateOpaquePreflight.CheckOpaquePreservation(unknownBytes,alteredUnknown,StateSha(unknownBytes)).BytePreserved,
                    "changing unreviewed field must fail preservation");
                var statePage=fullForm.Controls.Find("HubStateCompatibilityPage",true).OfType<HubStateCompatibilityPage>().Single();
                fullForm.SelectPreviewView("State");
                Require(fullForm.SelectedPreviewView=="State" && !statePage.GuestCheckEnabled,"actual full QA state page, real path access disabled in CI");
                var preflight=statePage.RunSyntheticComparison(fresh,freshCopy,StateSha(fresh));
                Require(preflight.MeasuredPreflightPass && !preflight.MigrationProven && statePage.CopyEnabled &&
                    statePage.ReportText.Contains("18/18") && statePage.ReportText.Contains("توافق الترقية غير مثبت"),
                    "actual read-only UI reports strict observed shape and byte preservation without upgrade claim");
                var unknownPage=statePage.RunSyntheticComparison(unknownBytes,unknownBytes.ToArray(),StateSha(unknownBytes));
                Require(unknownPage.MeasuredPreflightPass && !unknownPage.BaselineShape.MatchesFreshObservedShape &&
                    !statePage.ReportText.Contains("UnknownValueMarkerABC"),"actual UI retains unknown bytes, reports no values");
                var alteredPage=statePage.RunSyntheticComparison(fresh,StateBytes(wrongFixture),StateSha(fresh));
                Require(!alteredPage.MeasuredPreflightPass && !alteredPage.MigrationProven && fresh.SequenceEqual(freshCopy),
                    "actual UI rejects changed/type-wrong shadow and original input unchanged");
                foreach(var size in new[]{fullForm.MinimumSize,new Size(1060,760),new Size(1440,900)})
                {
                    fullForm.Size=size;
                    void NativeLayout(Control c){_=c.Handle;c.PerformLayout();foreach(Control ch in c.Controls)NativeLayout(ch);}
                    NativeLayout(fullForm);NativeLayout(fullForm);
                    var stateReport=statePage.Controls.Find("StateCompatibilityReport",true).OfType<TextBox>().Single();
                    var stateTitle=statePage.Controls.Find("StateCompatibilitySubtitle",true).OfType<Label>().Single();
                    var stateButton=statePage.Controls.Find("CheckStateShadow",true).OfType<Button>().Single();
                    var titleSize=TextRenderer.MeasureText(stateTitle.Text,stateTitle.Font,new Size(Math.Max(1,stateTitle.ClientSize.Width),int.MaxValue),
                        TextFormatFlags.WordBreak|TextFormatFlags.RightToLeft|TextFormatFlags.NoPrefix);
                    Require(stateReport.Height>=90 && stateButton.Height>=40 && titleSize.Height<=stateTitle.ClientSize.Height,
                        "state compatibility actual UI layout fits "+size);
                    Console.WriteLine("STATE_COMPATIBILITY_LAYOUT="+size+" REPORT="+stateReport.Height+" BUTTON="+stateButton.Height);
                }
                Console.WriteLine("ORIGINAL016_OBSERVED_SHAPE_FIELDS=18_UNKNOWN_COLLECTION_ELEMENTS_NOT_MAPPED");
                Console.WriteLine("OPAQUE_SYNTHETIC_SHADOW_NO_ORIGINAL_DATA_WRITE_NO_UPGRADE");
                assertions+=OracleOriginalOfflineVerifierQa.RunSynthetic();
                fullForm.SelectPreviewView("Update");
                var originalMetaUi=updatePage.ObserveOriginalMetadataForQa(OracleOriginalOfflineVerifierQa.OriginalManifest,
                    OracleOriginalOfflineVerifierQa.OriginalSignature);
                Require(originalMetaUi.ManifestAuthenticated && !originalMetaUi.PackageVerified && !originalMetaUi.InstallAllowed &&
                    !updatePage.OriginalGuestCheckEnabled && updatePage.ReportText.Contains("الحزمة لم تُفحص"),
                    "actual update page distinguishes original metadata verified from package unchecked and guest scope disabled in CI");
                foreach(var size in new[]{fullForm.MinimumSize,new Size(1060,760),new Size(1440,900)})
                {
                    fullForm.Size=size;
                    void NativeUpdateLayout(Control c){_=c.Handle;c.PerformLayout();foreach(Control ch in c.Controls)NativeUpdateLayout(ch);}
                    NativeUpdateLayout(fullForm);NativeUpdateLayout(fullForm);
                    var box=updatePage.Controls.Find("QaUpdateReport",true).OfType<TextBox>().Single();
                    var sub=updatePage.Controls.Find("QaUpdateSubtitle",true).OfType<Label>().Single();
                    var buttons=new[]{"QaUpdateCheck","CheckOriginalOfflineUpdate"}.Select(n=>updatePage.Controls.Find(n,true).OfType<Button>().Single()).ToArray();
                    var needed=TextRenderer.MeasureText(sub.Text,sub.Font,new Size(Math.Max(1,sub.ClientSize.Width),int.MaxValue),
                        TextFormatFlags.WordBreak|TextFormatFlags.RightToLeft|TextFormatFlags.NoPrefix);
                    Require(box.Height>=90 && buttons.All(b=>b.Height>=40) && needed.Height<=sub.ClientSize.Height,
                        "actual offline update page fits "+size);
                    Console.WriteLine("ORIGINAL_UPDATE_COMPATIBILITY_LAYOUT="+size+" REPORT="+box.Height+" BUTTONS="+string.Join(",",buttons.Select(b=>b.Height)));
                }
                Console.WriteLine("ORIGINAL_ORACLE_METADATA_VERIFIED_GUEST_FULL_PACKAGE_NOT_TESTED_IN_CI");
                // Real page persistence with only an inert text reference and an independent synthetic state.
                var stateFolder=Path.Combine(root,"library-state");
                Directory.CreateDirectory(stateFolder);
                var bPath=Path.Combine(stateFolder,"baseline-hub-state.json");
                var sPath=Path.Combine(stateFolder,"shadow-hub-state.json");
                var wPath=Path.Combine(stateFolder,"library-working-hub-state.json");
                var inertPath=Path.Combine(gamesRoot,"qa-reference.pkg");
                var baselineText=System.Text.Json.JsonSerializer.Serialize(observedTypesFixture);
                // Inject an unknown nested field into invented fixture only; preserve its raw bytes.
                baselineText=baselineText[..^1]+", \"UnknownFuture\": { \"Opaque\": [1, true, \"untouched\"] }}";
                var baselineBytes=Encoding.UTF8.GetBytes(baselineText);
                var bPin=Convert.ToHexString(SHA256.HashData(baselineBytes)).ToLowerInvariant();
                File.WriteAllBytes(bPath,baselineBytes); File.WriteAllBytes(sPath,baselineBytes);
                File.WriteAllText(inertPath,GuestLibraryWorkingStore.FixtureMarker,new UTF8Encoding(false));
                GuestLibraryWorkingStore OpenLibrary()=>new(stateFolder,bPin,p=>GuestLibraryWorkingStore.ValidateReference(cfg,p));
                try
                {
                    Require(!File.Exists(wPath)&&OpenLibrary().Entries.Count==0,"library open does not write original or working state");
                    using(var page=new SandboxGamesPage(cfg,OpenLibrary()))
                    {
                        page.Import(inertPath);
                        Require(page.LibraryCount==1&&File.Exists(wPath),"actual page persists inert reference");
                        page.Import(inertPath);
                        Require(page.LibraryCount==1,"actual page duplicate reference stays one");
                        var t=page.CheckEngineAsync();
                        limit.Restart();
                        while(!t.IsCompleted&&limit.Elapsed<TimeSpan.FromSeconds(30)){Application.DoEvents();Thread.Sleep(10);}
                        Require(t.IsCompletedSuccessfully&&t.Result&&!page.LaunchEnabled,"inert PKG reference cannot launch even with verified engine");
                    }
                    var exactExpected=baselineText.Replace("\"LibraryGames\":[]","\"LibraryGames\":"+System.Text.Json.JsonSerializer.Serialize(new[]{inertPath}));
                    Require(File.ReadAllText(wPath)==exactExpected,"only library array token changed; opaque bytes exact");
                    Require(File.ReadAllBytes(bPath).SequenceEqual(baselineBytes)&&File.ReadAllBytes(sPath).SequenceEqual(baselineBytes),"baseline and shadow byte-exact");
                    using(var reopened=new SandboxGamesPage(cfg,OpenLibrary()))
                    {
                        Require(reopened.LibraryCount==1&&!reopened.LaunchEnabled,"actual reopened page restores one reference safely");
                        reopened.SelectReferenceForQa(0);reopened.RemoveSelected();
                        Require(reopened.LibraryCount==0&&File.Exists(inertPath),"remove after reopen persists only reference removal");
                    }
                    Require(OpenLibrary().Entries.Count==0&&File.ReadAllText(wPath)==baselineText,"second restart empty; all state bytes restored");
                    File.WriteAllText(wPath,baselineText.Replace("\"untouched\"","\"modified\""));
                    Require(Denied(()=>OpenLibrary()),"outside-array mutation rejected");
                    File.Delete(wPath);
                    File.WriteAllText(inertPath,"not the inert marker");
                    Require(Denied(()=>GuestLibraryWorkingStore.ValidateReference(cfg,inertPath)),"non-fixture PKG rejected");
                    File.WriteAllText(inertPath,GuestLibraryWorkingStore.FixtureMarker,new UTF8Encoding(false));
                    var saved=OpenLibrary();File.AppendAllText(sPath," ");
                    Require(Denied(()=>saved.Save(new[]{inertPath}))&&!File.Exists(wPath),"changed shadow prevents writes");
                    File.WriteAllBytes(sPath,baselineBytes);
                    Console.WriteLine("LIBRARY_WORKING_COPY_UI_ADD_REOPEN_REMOVE_REOPEN_OPAQUE_BYTES_NO_GAME_NO_MIGRATION");
                }
                finally
                {
                    foreach(var f in new[]{bPath,sPath,wPath,inertPath})if(File.Exists(f))File.Delete(f);
                    if(!Directory.EnumerateFileSystemEntries(stateFolder).Any())Directory.Delete(stateFolder);
                }


            }
            finally
            {
                if (File.Exists(engineFile)) File.Delete(engineFile);
                if (File.Exists(gameFile)) File.Delete(gameFile);
                if (File.Exists(inventoryPath)) File.Delete(inventoryPath);
                if (Directory.Exists(runtimeRoot) && !Directory.EnumerateFileSystemEntries(runtimeRoot).Any()) Directory.Delete(runtimeRoot);
                if (Directory.Exists(gamesRoot) && !Directory.EnumerateFileSystemEntries(gamesRoot).Any()) Directory.Delete(gamesRoot);
            }
#if QA_STABLE_SHAPE
            if(assertions!=149) throw new InvalidDataException("Expected 149 actual preview assertions.");
#endif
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
