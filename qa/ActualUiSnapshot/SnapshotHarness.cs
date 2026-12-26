using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;

internal static class SnapshotHarness
{
    private static readonly BindingFlags AllMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static object New(Type type, params object?[] args) =>
        Activator.CreateInstance(type, AllMembers, null, args, null) ?? throw new InvalidOperationException(type.FullName);
    private static object? Invoke(object target, string name, params object?[] args) =>
        (target.GetType().GetMethod(name, AllMembers) ?? throw new MissingMethodException(name)).Invoke(target,args);
    private static string Text(object target,string name) =>
        (target.GetType().GetProperty(name,AllMembers)?.GetValue(target)?.ToString()) ?? "";
    private static string Sha(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
    private static void Require(bool good,string message) { if(!good) throw new InvalidOperationException(message); }
    private static void Pump() { for(int i=0;i<5;i++){Application.DoEvents();Thread.Sleep(35);} }
    private static void Finish(Task task)
    {
        var t=System.Diagnostics.Stopwatch.StartNew();
        while(!task.IsCompleted && t.Elapsed<TimeSpan.FromSeconds(30)){Application.DoEvents();Thread.Sleep(20);}
        Require(task.IsCompletedSuccessfully,"Actual operation did not succeed.");
        task.GetAwaiter().GetResult();
    }
    private static Control Find(Form form,string name) =>
        form.Controls.Find(name,true).Single();
    private static void Layout(Control p)
    {
        _=p.Handle;p.PerformLayout();
        foreach(Control child in p.Controls) Layout(child);
    }
    private static void Capture(Form form,string view,string file)
    {
        Require(Text(form,"SelectedPreviewView")==view,"Wrong real selected view.");
        Layout(form);Pump();form.Refresh();Pump();
        Require(form.Visible && form.IsHandleCreated && form.Width>=800 && form.Height>=650,"Actual window not visible or too small.");
        using var bitmap=new Bitmap(form.Width,form.Height,PixelFormat.Format32bppArgb);
        // Actual Windows control paint of the compiled WinForms window, no hand-rendered UI or mockup.
        form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
        var colors=new HashSet<int>();int nonBlank=0;
        for(int y=0;y<bitmap.Height;y+=4)for(int x=0;x<bitmap.Width;x+=4){
            var c=bitmap.GetPixel(x,y); colors.Add(c.ToArgb()); if(c.A>0 && c.R+c.G+c.B>30)nonBlank++;
        }
        Require(colors.Count>80 && nonBlank>1000,"Native snapshot appears blank or unrendered.");
        bitmap.Save(file,ImageFormat.Png);
        Console.WriteLine($"ACTUAL_UI_VIEW={view} PNG={Path.GetFileName(file)} WIDTH={bitmap.Width} HEIGHT={bitmap.Height} COLORS={colors.Count} SHA256={Sha(file)} BYTES={new FileInfo(file).Length}");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length!=2) return 2;
        ApplicationConfiguration.Initialize();
        string dll=Path.GetFullPath(args[0]), output=Path.GetFullPath(args[1]);
        Require(Sha(dll)=="555f5aa25039677e519ee0532061a84786f89cfab6cfc46cba79428e8a1d72d8","Not the verified exact QA79 assembly.");
        Directory.CreateDirectory(output);
        var work=Path.Combine(Path.GetTempPath(),"PS5-Public-Synthetic-Screenshot-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try {
            var a=Assembly.LoadFrom(dll);
            Type T(string n)=>a.GetType("PS5WindowsHub."+n,true)!;
            var files=T("DiagnosticFile");
            var baseline=T("DiagnosticBaseline");
            var panelType=T("DiagnosticsSettingsPanel");
            var root=Path.Combine(work,"integrity");
            Directory.CreateDirectory(root);
            var fixture=Path.Combine(root,"synthetic-fixture.txt");
            File.WriteAllText(fixture,"synthetic screenshot integrity fixture; no real user data",new UTF8Encoding(false));
            var item=New(files,"synthetic-fixture.txt",new FileInfo(fixture).Length,Sha(fixture));
            var list=Array.CreateInstance(files,1);list.SetValue(item,0);
            var reference=New(baseline,"QA synthetic fixture",list);
            var panel=New(panelType,reference);
            var gamesRoot=Path.Combine(work,"synthetic-games");Directory.CreateDirectory(gamesRoot);
            var gamePath=Path.Combine(gamesRoot,"synthetic-test-input.elf");
            File.WriteAllText(gamePath,"Not an executable; synthetic library display fixture. Never launch.",new UTF8Encoding(false));
            var cfg=New(T("SandboxRuntimeConfig"),Path.Combine(work,"no-engine"),Path.Combine(work,"no-inventory.json"),new string('0',64),gamesRoot);
            using var form=(Form)New(T("MainForm"),Path.Combine(work,"synthetic-settings.json"),panel,cfg);
            form.StartPosition=FormStartPosition.Manual;form.Location=new Point(8,8);
            form.Size=new Size(1060,760);
            form.Show();Pump();
            var gamePage=Find(form,"SandboxGamesPage");
            Invoke(gamePage,"Import",gamePath);
            Require((bool)(gamePage.GetType().GetProperty("LaunchEnabled",AllMembers)?.GetValue(gamePage)??true)==false,"Engine launch must remain disabled.");
            Capture(form,"Games",Path.Combine(output,"01-PS5-QA79-actual-games.png"));
            Invoke(form,"SelectPreviewView","Integrity");
            Invoke(panel,"SelectFolder",root);
            Finish((Task)Invoke(panel,"ScanSelectedAsync")!);
            Require(Text(panel,"ReportText").Contains("synthetic-fixture.txt | EXACT"),"Actual integrity scan fixture failed.");
            Capture(form,"Integrity",Path.Combine(output,"02-PS5-QA79-actual-integrity.png"));
            Invoke(form,"SelectPreviewView","GameLog");
            var logs=Find(form,"GameLogSettingsPanel");
            var path=Path.Combine(work,"synthetic-game-engine.log");
            File.WriteAllText(path,"Engine started\nVK_ERROR_DEVICE_LOST\nexit code 1\naccess violation\nVulkan initialization failed\n",new UTF8Encoding(false));
            Invoke(logs,"SelectLog",path);
            Finish((Task)Invoke(logs,"AnalyzeSelectedAsync")!);
            Require(Text(logs,"ReportText").Contains("VK_ERROR_DEVICE_LOST") && Text(logs,"ReportText").Contains("سطر 2:"),"Actual log scan fixture failed.");
            Capture(form,"GameLog",Path.Combine(output,"03-PS5-QA79-actual-game-log.png"));
            Invoke(form,"SelectPreviewView","Update");
            Invoke(Find(form,"SandboxUpdatePage"),"RunCheck");
            Require(Text(Find(form,"SandboxUpdatePage"),"ReportText").Contains("0.1.2"),"Actual QA feed fixture failed.");
            Capture(form,"Update",Path.Combine(output,"04-PS5-QA79-actual-qa-update.png"));
            form.Close();Pump();
            Require(Directory.GetFiles(output,"*.png").Length==4,"Wrong capture count.");
            Console.WriteLine("EXACT_QA79_ACTUAL_WINFORMS_CAPTURE_4_PNG_SYNTHETIC_ONLY_NO_GAME_NO_ENGINE_NO_STABLE_UPDATE");
            return 0;
        } catch(Exception e) {Console.Error.WriteLine(e);return 1;}
        finally { if(Directory.Exists(work))Directory.Delete(work,true); }
    }
}
