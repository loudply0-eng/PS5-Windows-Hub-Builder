using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace PS5WindowsHub;

internal sealed record HubStateReadinessReceipt(HubStatePreservationPlan Opaque, Original016ShapeCheck BaselineShape,
    Original016ShapeCheck? ShadowShape)
{
    internal bool MeasuredPreflightPass => BaselineShape.KnownFieldsMatch && ShadowShape?.KnownFieldsMatch == true && Opaque.BytePreserved;
    internal bool MigrationProven => false;
}

// Only full QA guest workspace. The ordinary original path is never opened by this UI.
internal sealed class HubStateCompatibilityPage : UserControl
{
    private const string ShadowRoot = @"C:\QARuntime\StateShadow";
    private readonly string? expectedPin;
    private readonly TextBox report = new() { Name="StateCompatibilityReport", Dock=DockStyle.Fill, Multiline=true, ReadOnly=true,
        ScrollBars=ScrollBars.Vertical, WordWrap=true, BackColor=PreviewTheme.Field, ForeColor=PreviewTheme.Text, Font=new Font("Segoe UI",11F), RightToLeft=RightToLeft.Yes };
    private readonly PreviewReadableButton check = new() { Name="CheckStateShadow", Text="فحص نسختي البيانات التجريبيتين", Dock=DockStyle.Fill };
    private readonly PreviewReadableButton copy = new() { Name="CopyStateReport", Text="نسخ تقرير التوافق", Dock=DockStyle.Fill, Enabled=false };
    private bool busy;

    internal HubStateCompatibilityPage(string? expectedPin)
    {
        this.expectedPin=expectedPin;
        Name="HubStateCompatibilityPage"; BackColor=PreviewTheme.Surface; RightToLeft=RightToLeft.Yes;
        var card=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=5, Padding=new Padding(18), BackColor=PreviewTheme.Surface };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60));card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,80));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute,26));
        card.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        void Wide(Control c,int row){card.Controls.Add(c,0,row);card.SetColumnSpan(c,2);}
        Wide(new Label {Name="StateCompatibilityTitle",Text="توافق بيانات الإصدار الأصلي",Dock=DockStyle.Fill,ForeColor=PreviewTheme.Text,
            Font=new Font("Segoe UI",18F,FontStyle.Bold), TextAlign=ContentAlignment.MiddleRight},0);
        Wide(new Label{Name="StateCompatibilitySubtitle",Text="فحص أسماء وأنواع 18 حقلاً شوهدت في الحالة الجديدة للإصدار 0.1.6. تُقرأ نسختا اختبار معزولتان فقط، ولا تُنقل الإعدادات أو تُكتب ملفات الأصل.",
            Dock=DockStyle.Fill,ForeColor=PreviewTheme.Muted,Font=new Font("Segoe UI",11F),TextAlign=ContentAlignment.MiddleRight},1);
        foreach(var b in new Button[]{check,copy}) {
            b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=1;b.FlatAppearance.BorderColor=PreviewTheme.Border;
            b.BackColor=PreviewTheme.Secondary;b.ForeColor=PreviewTheme.Text;b.Font=new Font("Segoe UI",11F,FontStyle.Bold);
            b.Margin=new Padding(4,6,4,6);b.MinimumSize=new Size(0,40);b.UseVisualStyleBackColor=false;
        }
        check.BackColor=PreviewTheme.Primary;check.FlatAppearance.BorderColor=PreviewTheme.Accent;
        card.Controls.Add(check,0,2);card.Controls.Add(copy,1,2);
        Wide(new Label{Text="نتيجة القراءة والتحقق",Dock=DockStyle.Fill,ForeColor=PreviewTheme.Text,Font=new Font("Segoe UI",10F,FontStyle.Bold),TextAlign=ContentAlignment.MiddleRight},3);
        Wide(report,4);Controls.Add(card);
        bool configured=expectedPin is {Length:64} && expectedPin.All(Uri.IsHexDigit) &&
            string.Equals(Environment.UserName,"WDAGUtilityAccount",StringComparison.OrdinalIgnoreCase);
        check.Enabled=configured;
        report.Text=configured
            ? "نسخ الاختبار فقط: baseline-hub-state.json و shadow-hub-state.json داخل مجلد Sandbox المخصص. اضغط الفحص."
            : "لم تُجهّز نسختا الظل وبصمة المصدر الموثوقة لهذه الجلسة. لا تتم قراءة AppData الأصلية.";
        check.Click+=async (_,_)=>await CheckGuestShadowAsync();
        copy.Click+=(_,_)=>{if(copy.Enabled)try{Clipboard.SetText(report.Text);}catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(this,"تعذّر النسخ حالياً.");}};
    }

    private static byte[] ReadGuestShadow(string fixedFileName)
    {
        if(!string.Equals(Environment.UserName,"WDAGUtilityAccount",StringComparison.OrdinalIgnoreCase) ||
            fixedFileName is not ("baseline-hub-state.json" or "shadow-hub-state.json"))
            throw new InvalidDataException("Approved synthetic guest shadow only.");
        var file=Path.Combine(ShadowRoot,fixedFileName);
        for(DirectoryInfo? d=new(ShadowRoot);d is not null;d=d.Parent)
            if((d.Attributes & FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("Linked shadow directory rejected.");
        if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
            throw new InvalidDataException("Linked/nonfile input rejected.");
        using var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(f.Length is <=0 or >HubStateOpaquePreflight.MaximumBytes)throw new InvalidDataException("Shadow input size invalid.");
        var bytes=new byte[checked((int)f.Length)];f.ReadExactly(bytes);
        if(f.ReadByte()!=-1)throw new InvalidDataException("Shadow input changed.");
        return bytes;
    }

    private async Task CheckGuestShadowAsync()
    {
        if(busy||!check.Enabled||expectedPin is null)return;
        busy=true;check.Enabled=copy.Enabled=false;
        try{
            var result=await Task.Run(()=>CompareSynthetic(ReadGuestShadow("baseline-hub-state.json"),
                ReadGuestShadow("shadow-hub-state.json"),expectedPin));
            if(!IsDisposed&&!Disposing) ShowResult(result);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        { if(!IsDisposed&&!Disposing) report.Text="رفض الفحص: النسختان التجريبيتان أو بصمة المصدر أو صيغة البيانات غير صالحة. لم يُكتب أي ملف."; }
        finally{busy=false;if(!IsDisposed&&!Disposing)check.Enabled=true;}
    }

    // Same pure comparison path as the guest button; used with invented bytes in CI.
    private static HubStateReadinessReceipt CompareSynthetic(byte[] baseline,byte[] shadow,string expectedSha)
    {
        var opaque=HubStateOpaquePreflight.CheckOpaquePreservation(baseline,shadow,expectedSha);
        return new(opaque,Original016MeasuredShape.Check(opaque.Original),
            opaque.Shadow is null?null:Original016MeasuredShape.Check(opaque.Shadow));
    }

    internal HubStateReadinessReceipt RunSyntheticComparison(byte[] baseline, byte[] shadow, string expectedSha)
    {
        var result=CompareSynthetic(baseline,shadow,expectedSha);
        ShowResult(result);return result;
    }

    private void ShowResult(HubStateReadinessReceipt result)
    {
        var sb=new StringBuilder()
            .AppendLine("فحص شكل البيانات دون قراءة القيم في التقرير:")
            .AppendLine($"الحقول المطلوبة في المصدر: {result.BaselineShape.RequiredFieldsMatched}/18")
            .AppendLine($"الحقول المطلوبة في الظل: {result.ShadowShape?.RequiredFieldsMatched??0}/18")
            .AppendLine(result.BaselineShape.MatchesFreshObservedShape?"شكل الحالة الجديدة المرصودة مطابق.":"هناك حقول أو أشكال إضافية تحتاج المراجعة.")
            .AppendLine(result.Opaque.BytePreserved?"تطابق بايتات النسختين بالكامل.":"النسختان تختلفان أو نسخة الظل غير صالحة؛ لا كتابة.")
            .AppendLine(result.MeasuredPreflightPass?"نجح الفحص الأولي للأشكال وحفظ البايتات فقط.":"لم يجتز الفحص الأولي.")
            .AppendLine("عناصر المصفوفات الممتلئة لم تُثبت، ولا توجد خريطة نقل للحقول.")
            .AppendLine($"أشكال غير مراجعة في المصدر: {result.BaselineShape.UnreviewedShapes.Count}")
            .AppendLine($"الحقول المفقودة أو مختلفة النوع: {result.BaselineShape.Missing.Count+result.BaselineShape.WrongType.Count}")
            .AppendLine("لا ترحيل ولا كتابة ولا تثبيت ولا تحديث رسمي؛ توافق الترقية غير مثبت.");
        report.Text=sb.ToString();copy.Enabled=true;
    }
    internal string ReportText=>report.Text;
    internal bool GuestCheckEnabled=>check.Enabled;
    internal bool CopyEnabled=>copy.Enabled;
}
