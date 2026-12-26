using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace PS5WindowsHub;

internal sealed record LogEvidence(int Line, string Text);
internal sealed record GameLogFinding(string Category, string Confidence, string NextStep,
    IReadOnlyList<LogEvidence> Evidence);
internal static class GameLogAnalyzer
{
    internal const int MaximumBytes = 512 * 1024;
    internal const int MaximumEvidenceChars = 240;
    private sealed record Rule(string Category, string Confidence, string Next, string[] Signatures);
    private static readonly Rule[] Rules =
    {
        new("MEMORY", "قوية", "افحص أول عنوان وصول غير صالح والمكدس وإصدار المحرك قرب هذا السطر؛ لا تغيّر إعدادات الذاكرة بالتخمين.",
            new[] { "0xc0000005", "access violation", "segmentation fault", "null pointer dereference", "null memory access", "invalid memory access" }),
        new("GRAPHICS", "قوية", "راجع اسم البطاقة وبرنامج التشغيل وإصدار واجهة الرسوميات وأول أمر رسومي فاشل في السجل.",
            new[] { "vk_error_device_lost", "vk_error_initialization_failed", "dxgi_error_device_removed", "dxgi_error_device_hung", "graphics command failure", "graphics command failed", "vulkan initialization failed", "failed to create graphics pipeline" }),
        new("DEPENDENCY", "قوية", "تحقق من وجود المكتبة أو الاعتماد المذكور وإصدارها ومعماريتها من الحزمة الرسمية؛ لا تنزّل ملفات DLL عشوائية.",
            new[] { "0xc0000135", "dllnotfoundexception", "missing dependency", "failed to load library", "could not load library", "module could not be found", "missing dll", "dependency not found" }),
        new("FORMAT", "متوسطة", "راجع نوع الملف وصيغته وإصدار المحرك ودعم المدخلات الموثّق، دون تحويل أو تعديل اللعبة.",
            new[] { "unsupported executable format", "unsupported package format", "unsupported file format", "invalid elf header", "invalid executable format" }),
        new("CAPABILITY", "متوسطة", "راجع دعم الميزة أو الوظيفة المذكورة في وثائق إصدار المحرك؛ وجودها لا يثبت أن اللعبة كاملة قابلة للتشغيل.",
            new[] { "required feature not supported", "feature not supported", "unimplemented syscall", "unimplemented function", "unsupported opcode", "not implemented:","required capability missing" })
    };

    internal static string CategoryName(string category) => category switch
    {
        "MEMORY" => "الوصول إلى الذاكرة",
        "GRAPHICS" => "الرسوميات أو برنامج التشغيل",
        "DEPENDENCY" => "اعتماد أو مكتبة مفقودة",
        "FORMAT" => "صيغة ملف غير مدعومة",
        "CAPABILITY" => "ميزة غير مدعومة في المحرك",
        _ => "لم يتحدد السبب"
    };

    private static bool Positive(string line) =>
        !line.Contains("no error", StringComparison.OrdinalIgnoreCase) &&
        !line.Contains("no access violation", StringComparison.OrdinalIgnoreCase) &&
        !line.Contains("not an access violation", StringComparison.OrdinalIgnoreCase) &&
        !line.Contains("false alarm", StringComparison.OrdinalIgnoreCase) &&
        !line.Contains("example:", StringComparison.OrdinalIgnoreCase) &&
        !line.Contains("not detected", StringComparison.OrdinalIgnoreCase);

    private static string EvidenceText(string line) =>
        line.Length <= MaximumEvidenceChars ? line : line[..MaximumEvidenceChars] + " … [مقتطع]";

    internal static GameLogFinding Analyze(string text)
    {
        Rule? first = null;
        var evidence = new List<LogEvidence>();
        var generic = new List<LogEvidence>();
        using var reader = new StringReader(text);
        int n = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            n++;
            if (!Positive(line)) continue;
            // Each line is considered chronologically; generic termination alone cannot establish cause.
            var rule = Rules.FirstOrDefault(r => r.Signatures.Any(sig => line.Contains(sig, StringComparison.OrdinalIgnoreCase)));
            if (rule is not null)
            {
                first ??= rule;
                if (rule.Category == first.Category && evidence.Count < 3)
                    evidence.Add(new(n, EvidenceText(line)));
            }
            else if (generic.Count < 2 && new[] { "fatal", "error", "crash", "exit code", "exception" }
                .Any(sig => line.Contains(sig, StringComparison.OrdinalIgnoreCase)))
                generic.Add(new(n, EvidenceText(line)));
        }
        if (first is not null) return new(first.Category, first.Confidence, first.Next, evidence);
        return new("UNKNOWN", "منخفضة", "السجل لا يحتوي على خطأ معروف كافٍ. التقط سجلاً يبدأ قبل العطل، وراجع أول خطأ للمحرك؛ رقم الخروج وحده ليس سبباً.",
            generic);
    }

    internal static GameLogFinding AnalyzeFile(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException("اختر ملفاً محلياً.");
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (root is null || root.Length != 3 || root[1] != ':' || root[2] != Path.DirectorySeparatorChar)
            throw new InvalidDataException("لا تُقرأ ملفات الشبكة.");
        if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
            throw new InvalidDataException("اختر محرك أقراص محلياً.");
        if (!new[] { ".log", ".txt" }.Contains(Path.GetExtension(full), StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("الملفات المدعومة: LOG و TXT فقط.");
        for (var dir = new FileInfo(full).Directory; dir is not null; dir = dir.Parent)
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("لا تُقرأ المجلدات المرتبطة.");
        if ((File.GetAttributes(full) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("لا تُقرأ الملفات المرتبطة أو المجلدات.");
        using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.SequentialScan);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("حجم السجل يتجاوز 512 كيلوبايت؛ اختر مقطعاً نصياً أصغر.");
        byte[] buffer = new byte[MaximumBytes + 1];
        var total = 0;
        while (total < buffer.Length)
        {
            var n = stream.Read(buffer, total, buffer.Length - total);
            if (n == 0) break;
            total += n;
        }
        if (total > MaximumBytes) throw new InvalidDataException("حجم السجل يتجاوز 512 كيلوبايت.");
        Encoding encoding = new UTF8Encoding(false, true);
        int offset = 0;
        if (total >= 3 && buffer[0] == 0xef && buffer[1] == 0xbb && buffer[2] == 0xbf) offset = 3;
        else if (total >= 2 && buffer[0] == 0xff && buffer[1] == 0xfe) { encoding = new UnicodeEncoding(false, true, true); offset = 2; }
        else if (total >= 2 && buffer[0] == 0xfe && buffer[1] == 0xff) { encoding = new UnicodeEncoding(true, true, true); offset = 2; }
        var text = encoding.GetString(buffer, offset, total - offset);
        if (text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw new InvalidDataException("الملف ليس سجلاً نصياً صالحاً.");
        return Analyze(text);
    }
}

internal sealed class GameLogSettingsPanel : UserControl
{
    private readonly TextBox pathBox = new() { Name = "GameLogPath", Dock = DockStyle.Fill, ReadOnly = true,
        Font = new Font("Segoe UI", 11F), BackColor = Color.White, ForeColor = Color.FromArgb(28, 43, 63), RightToLeft = RightToLeft.No };
    private readonly TextBox report = new() { Name = "GameLogReport", Dock = DockStyle.Fill, ReadOnly = true,
        Multiline = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 11F),
        BackColor = Color.White, ForeColor = Color.FromArgb(28, 43, 63), RightToLeft = RightToLeft.Yes };
    private readonly PreviewReadableButton choose = new() { Name = "GameLogChoose", Text = "١. اختيار السجل", Dock = DockStyle.Fill };
    private readonly PreviewReadableButton analyze = new() { Name = "GameLogAnalyze", Text = "٢. تحليل السبب المحتمل", Dock = DockStyle.Fill, Enabled = false };
    private readonly PreviewReadableButton copy = new() { Name = "GameLogCopy", Text = "٣. نسخ التقرير", Dock = DockStyle.Fill, Enabled = false };
    private bool busy;

    internal GameLogSettingsPanel()
    {
        Name = "GameLogSettingsPanel";
        RightToLeft = RightToLeft.Yes;
        BackColor = Color.FromArgb(22, 30, 43);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4,
            Padding = new Padding(8), BackColor = BackColor };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var title = new Label { Name = "GameLogTitle", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            ForeColor = Color.White, TextAlign = ContentAlignment.MiddleRight,
            Text = "تحليل سجل اللعبة — قراءة محلية فقط\nاختر ملف TXT أو LOG حتى 512 كيلوبايت. يحدد أول خطأ محتمل، ولا يثبت سبب العطل النهائي." };
        layout.Controls.Add(title, 0, 0); layout.SetColumnSpan(title, 3);
        layout.Controls.Add(pathBox, 0, 1); layout.SetColumnSpan(pathBox, 3);
        foreach (var b in new Button[] { choose, analyze, copy })
        {
            b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(105, 154, 207);
            b.BackColor = Color.FromArgb(43, 62, 89); b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI", 11F, FontStyle.Bold); b.RightToLeft = RightToLeft.Yes;
            b.TextAlign = ContentAlignment.MiddleCenter; b.MinimumSize = new Size(0, 38);
            b.Margin = new Padding(4); b.Cursor = Cursors.Hand; b.UseVisualStyleBackColor = false;
        }
        analyze.BackColor = Color.FromArgb(26, 92, 175);
        layout.Controls.Add(choose, 0, 2); layout.Controls.Add(analyze, 1, 2); layout.Controls.Add(copy, 2, 2);
        layout.Controls.Add(report, 0, 3); layout.SetColumnSpan(report, 3); Controls.Add(layout);
        report.Text = "اختر سجلاً من جهازك. لا يجري رفعه أو تعديل ملفات اللعبة. قد تحتوي الأسطر المنسوخة على معلومات خاصة؛ راجعها قبل مشاركتها.";
        choose.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Title = "اختيار سجل محرك اللعبة", Filter = "السجلات النصية (*.log;*.txt)|*.log;*.txt", CheckFileExists = true, Multiselect = false };
            if (dialog.ShowDialog(this) == DialogResult.OK) SelectLog(dialog.FileName);
        };
        analyze.Click += async (_, _) => await AnalyzeSelectedAsync();
        copy.Click += (_, _) =>
        {
            if (!copy.Enabled) return;
            try { Clipboard.SetText(report.Text); }
            catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(this, "تعذّر النسخ حالياً."); }
        };
    }

    internal bool IsReadOnly => pathBox.ReadOnly && report.ReadOnly;
    internal string ReportText => report.Text;
    internal bool CopyEnabled => copy.Enabled;
    internal void SelectLog(string path)
    {
        if (busy) return;
        pathBox.Text = path;
        analyze.Enabled = !string.IsNullOrWhiteSpace(path);
        copy.Enabled = false;
        report.Text = "تم اختيار السجل. اضغط تحليل السبب المحتمل.";
    }

    internal async Task<GameLogFinding?> AnalyzeSelectedAsync()
    {
        if (busy || string.IsNullOrWhiteSpace(pathBox.Text)) return null;
        busy = true;
        choose.Enabled = analyze.Enabled = copy.Enabled = false;
        string path = pathBox.Text;
        report.Text = "جاري تحليل السجل محلياً...";
        try
        {
            var finding = await Task.Run(() => GameLogAnalyzer.AnalyzeFile(path));
            if (!IsDisposed && !Disposing)
            {
                var sb = new StringBuilder().AppendLine("الفئة المرجحة: " + GameLogAnalyzer.CategoryName(finding.Category))
                    .AppendLine("الثقة في تصنيف الدليل: " + finding.Confidence)
                    .AppendLine("السبب النهائي غير مثبت؛ هذا تحليل أنماط نصية وليس إصلاحاً أو اختبار تشغيل.")
                    .AppendLine().AppendLine("الخطوة التشخيصية التالية: " + finding.NextStep).AppendLine()
                    .AppendLine("أدلة من السجل (بحد أقصى 3 أسطر):");
                foreach (var ev in finding.Evidence) sb.AppendLine($"سطر {ev.Line}: {ev.Text}");
                if (finding.Evidence.Count == 0) sb.AppendLine("لا توجد أسطر كافية.");
                sb.AppendLine().AppendLine("راجع النص قبل مشاركته؛ لم يتم رفع أي بيانات.");
                report.Text = sb.ToString();
                copy.Enabled = true;
            }
            return finding;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (!IsDisposed && !Disposing)
                report.Text = "تعذّر قراءة السجل. " + (ex is InvalidDataException ? ex.Message : "تحقق من نوع الملف ومساره وصلاحية قراءته.");
            return null;
        }
        finally
        {
            busy = false;
            if (!IsDisposed && !Disposing) choose.Enabled = analyze.Enabled = true;
        }
    }
}
