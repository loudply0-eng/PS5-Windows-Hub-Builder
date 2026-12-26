using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
