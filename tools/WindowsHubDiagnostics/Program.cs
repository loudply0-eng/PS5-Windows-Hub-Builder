using System.Security.Cryptography;
using System.Diagnostics;
using System.Text;

namespace WindowsHubDiagnostics;

internal record Spec(string Name,long Bytes,string Sha256);
internal record Result(string Name,string Status,string Detail);
internal sealed record Baseline(string Version,Spec[] Files);
internal static class Verify
{
    public static readonly Dictionary<string,Baseline> Baselines=new()
    {
        ["PS5 Windows Hub"]=new("0.1.6",new[]{
            new Spec("PS5-Windows-Hub.exe",162698240,"b15efd0d5b8f0aee5bda2a2be97da01b07f57559d2546fcb218fabfc6a47a0eb"),
            new Spec("PS5-Windows-Hub.dll",252416,"31d5c08ade1fee27937cb73a80e9a3a2bdb0f4c74ecac289aa0a63aab41fced1")}),
        ["Xbox Game Hub"]=new("0.1.12",new[]{
            new Spec("XboxHub.exe",139911212,"5c5aed24727c3b0c7de106d1a886ea6230f4a93ea6e13260f683497a0224c847"),
            new Spec("XboxHub.Updater.exe",73561115,"fa0907a8b703ed6afa5397d5168dd167f178abacbfa1a1d82782d57e90e9d966")})
    };
    public static Result Scan(string root,Spec item)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name != Path.GetFileName(item.Name) || item.Name is "." or "..")
                return new(item.Name,"REJECTED","Invalid file name.");
            string full=Path.GetFullPath(root);
            if (!Directory.Exists(full)) return new(item.Name,"MISSING","Folder not found.");
            if ((File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0) return new(item.Name,"REJECTED","Linked folder; choose physical folder.");
            string path=Path.Combine(full,item.Name);
            if (!File.Exists(path)) return new(item.Name,"MISSING","Expected file not found.");
            if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return new(item.Name,"REJECTED","Linked file is not read.");
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*128,FileOptions.SequentialScan);
            long length=stream.Length;
            if(length!=item.Bytes) return new(item.Name,"DIFFERENT",$"Size {length:N0}; expected {item.Bytes:N0}. Could be another release; not a corruption claim.");
            string hash=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            string status=hash==item.Sha256?"EXACT":"DIFFERENT";
            return new(item.Name,status,$"Bytes {length:N0} · SHA-256 {hash}");
        }
        catch(Exception x) when(x is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(item.Name,"UNAVAILABLE",x.GetType().Name+"; no file changes.");
        }
    }
    public static int Test()
    {
        var root=Path.Combine(Path.GetTempPath(),"hub-diagnostics-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var a=Encoding.UTF8.GetBytes("approved");
            var item=new Spec("sample.exe",a.Length,Convert.ToHexString(SHA256.HashData(a)).ToLowerInvariant());
            bool[] results=new bool[6];
            results[0]=Scan(root,item).Status=="MISSING";
            File.WriteAllBytes(Path.Combine(root,item.Name),a);
            results[1]=Scan(root,item).Status=="EXACT";
            results[2]=Scan(root,item with {Sha256=new string('0',64)}).Status=="DIFFERENT";
            results[3]=Scan(root,item with {Bytes=1}).Status=="DIFFERENT";
            results[4]=Scan(root,item with {Name="../outside.exe"}).Status=="REJECTED";
            results[5]=File.ReadAllBytes(Path.Combine(root,item.Name)).SequenceEqual(a);
            return results.All(x=>x)?0:1;
        }
        finally
        {
            // This path is created by this test and contains only its one fixture.
            string file=Path.Combine(root,"sample.exe");
            if(File.Exists(file)) File.Delete(file);
            Directory.Delete(root);
        }
    }
}
internal sealed class MainWindow:Form
{
    readonly ComboBox app=new(){DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
    readonly TextBox root=new(){ReadOnly=true,Dock=DockStyle.Fill};
    readonly TextBox report=new(){ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,Font=new Font("Segoe UI",11f),WordWrap=true,BackColor=Color.White,ForeColor=Color.FromArgb(28,43,63)};
    readonly Button choose=new(){Text="اختيار مجلد البرنامج",Dock=DockStyle.Fill};
    readonly Button scan=new(){Text="فحص الملفات",Dock=DockStyle.Fill,Enabled=false};
    readonly Button copy=new(){Text="نسخ التقرير",Dock=DockStyle.Fill,Enabled=false};
    public MainWindow()
    {
        Text="Windows Hub Diagnostics | تشخيص المحاكيين";
        Size=new Size(950,600);MinimumSize=new Size(760,440);
        StartPosition=FormStartPosition.CenterScreen;Font=new Font("Segoe UI",11f);
        BackColor=Color.FromArgb(240,244,251);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=3,RowCount=5};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,55));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        var title=new Label{Text="تشخيص ملفات PS5 و Xbox  |  قراءة فقط\nيُقارن بالنسخ الرسمية المعروفة ولا يعدّل ملفاتك.",Dock=DockStyle.Fill,Font=new Font("Segoe UI",12f,FontStyle.Bold),RightToLeft=RightToLeft.Yes,AutoSize=false,Padding=new Padding(5),TextAlign=ContentAlignment.MiddleRight};
        layout.Controls.Add(title,0,0);layout.SetColumnSpan(title,3);
        app.Items.AddRange(Verify.Baselines.Keys.ToArray());app.SelectedIndex=0;
        layout.Controls.Add(app,0,1);layout.SetColumnSpan(app,3);
        layout.Controls.Add(root,0,2);layout.Controls.Add(choose,1,2);layout.Controls.Add(scan,2,2);
        layout.Controls.Add(report,0,3);layout.SetColumnSpan(report,3);
        layout.Controls.Add(copy,2,4);Controls.Add(layout);
        report.Text="اختر المحاكي، ثم مجلد الملفات التنفيذية. لن يتم رفع أي معلومات أو تعديل أي ملف.";
        choose.Click+=(_,_)=>{using var f=new FolderBrowserDialog{Description="اختر مجلد ملفات البرنامج التنفيذية",UseDescriptionForTitle=true};if(f.ShowDialog(this)==DialogResult.OK){root.Text=f.SelectedPath;scan.Enabled=true;copy.Enabled=false;report.Clear();}};
        app.SelectedIndexChanged+=(_,_)=>{root.Clear();scan.Enabled=false;copy.Enabled=false;report.Clear();};
        scan.Click+=async(_,_)=>{
            scan.Enabled=choose.Enabled=app.Enabled=false;copy.Enabled=false;
            var name=(string)app.SelectedItem!;var baseLine=Verify.Baselines[name];var path=root.Text;
            report.Text="جاري الفحص...";
            try
            {
                var rows=await Task.Run(()=>baseLine.Files.Select(s=>Verify.Scan(path,s)).ToArray());
                var b=new StringBuilder().AppendLine(name+" | baseline "+baseLine.Version).AppendLine("READ-ONLY; exact hash comparison, not a runtime/game test.").AppendLine();
                foreach(var r in rows)b.AppendLine(r.Name+" | "+r.Status).AppendLine(r.Detail).AppendLine();
                b.AppendLine(rows.All(r=>r.Status=="EXACT")?"الملفات تطابق الإصدار المرجعي.":"بعض الملفات مفقودة أو مختلفة أو غير قابلة للقراءة. هذا لا يثبت وجود تلف.");
                report.Text=b.ToString();copy.Enabled=true;
            }
            catch(Exception e){report.Text="تعذّر إكمال الفحص: "+e.GetType().Name;}
            finally{scan.Enabled=choose.Enabled=app.Enabled=true;}
        };
        copy.Click+=(_,_)=>{if(!string.IsNullOrEmpty(report.Text)){try{Clipboard.SetText(report.Text);}catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(this,"تعذر النسخ حالياً.");}}};
    }
}
internal static class Program
{
    [STAThread] static int Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--self-test")return Verify.Test();
        ApplicationConfiguration.Initialize();Application.Run(new MainWindow());return 0;
    }
}
