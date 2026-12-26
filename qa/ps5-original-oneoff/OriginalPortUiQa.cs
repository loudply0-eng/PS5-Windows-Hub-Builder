using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Public synthetic QA host. Actual original launcher WinForms source is compiled separately.
// No game, updater, package opening, real feed or production data is used.
internal static class OriginalPortUiQa
{
    private static IEnumerable<Control> Walk(Control root)
    { yield return root;foreach(Control c in root.Controls)foreach(var x in Walk(c))yield return x; }
    private static Control Named(Control root,string name)=>Walk(root).Single(x=>x.Name==name);
    private static Button ButtonText(Control root,string text)=>Walk(root).OfType<Button>().Single(x=>x.Text==text);
    private static void Require(bool good,string code){if(!good)throw new InvalidOperationException(code);}
    private static object Call(Control c,string name,params object[] args)=>
        c.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)?.Invoke(c,args)??new object();
    private static string Text(Control c,string name)=>Named(c,name).Text;
    private static void Pump(){for(int i=0;i<5;i++){Application.DoEvents();Thread.Sleep(30);}}
    private static string Sha(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length!=1||(args[0]!="baseline"&&args[0]!="candidate"))return 81;
        var mode=args[0];
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
        var result=Path.Combine(root,mode+"-ui.json");
        var code="STARTUP";
        try
        {
            string dll=Path.Combine(root,mode,"PS5-Windows-Hub.dll");
            var asm=Assembly.LoadFrom(dll);
            Require(asm.GetName().Name=="PS5-Windows-Hub"&&asm.GetName().Version.ToString()=="0.1.6.0","ASSEMBLY_IDENTITY");
            asm.GetType("ApplicationConfiguration",true).GetMethod("Initialize",BindingFlags.Public|BindingFlags.Static).Invoke(null,null);
            using var form=(Form)Activator.CreateInstance(asm.GetType("PS5WindowsHub.MainForm",true),true);
            form.Text+=" | isolated QA only";
            form.Show();Pump();
            Require(form.Visible&&form.IsHandleCreated,"MAINFORM_VISIBLE");
            code="ORIGINAL_NAVIGATION";
            // Observe and preserve existing user-facing original controls; do not activate engine/update/addon actions.
            var before=Walk(form).OfType<Button>().ToArray();
            Require(before.Any(b=>b.Text=="مكتبة الألعاب")&&before.Any(b=>b.Text=="الرسوم والأداء")&&
                before.Any(b=>b.Text=="التعريب والإضافات"),"ORIGINAL_NAVIGATION_PRESENT");
            var settings=ButtonText(form,"الإعدادات العامة");
            settings.PerformClick();Pump();
            var update=ButtonText(form,"تحقق من التحديثات");
            Require(update.Visible,"ACTUAL_GENERAL_SETTINGS_OPEN");
            Require(Walk(form).Any(c=>c.Text=="لغة واجهة المحاكي"),"ORIGINAL_LANGUAGE_SETTING_PRESENT");
            bool diagnostics=Walk(form).Any(c=>c.Name=="OriginalHubDiagnostics");
            Require(diagnostics==(mode=="candidate"),"DIAGNOSTICS_BUTTON_EXPECTATION");
            bool clipboardTested=false;string clipboardReason="NOT_CANDIDATE";
            if(mode=="candidate")
            {
                code="DIAGNOSTICS_BUTTON_CLICK";
                var button=(Button)Named(form,"OriginalHubDiagnostics");
                Require(button.Visible&&button.Enabled,"DIAGNOSTICS_BUTTON_VISIBLE");
                var fixture=Path.Combine(root,"fixture");Directory.CreateDirectory(fixture);
                string x=Path.Combine(fixture,"PS5-Windows-Hub.exe"), y=Path.Combine(fixture,"PS5-Windows-Hub.dll"), log=Path.Combine(fixture,"qa.log");
                File.WriteAllText(x,"inert executable-name marker");File.WriteAllText(y,"inert dll-name marker");
                File.WriteAllText(log,"synthetic startup\nVK_ERROR_DEVICE_LOST\nprocess exited code 1");
                var pins=new[]{Sha(x),Sha(y),Sha(log)};
                string modalFailure=null;bool modalOk=false;
                using var timer=new System.Windows.Forms.Timer{Interval=100};
                timer.Tick+=async (_,__)=>{
                    var dialog=Application.OpenForms.Cast<Form>().SingleOrDefault(f=>f.Name=="OriginalHubDiagnosticsDialog");
                    if(dialog==null)return;
                    timer.Stop();
                    try
                    {
                        var tabs=(TabControl)Named(dialog,"OriginalDiagnosticsTabs");
                        Require(tabs.TabPages.Count==2,"ACTUAL_DIAGNOSTICS_TWO_TABS");
                        Require(dialog.BackColor==Color.FromArgb(12,19,31)&&tabs.TabPages.Cast<TabPage>().All(t=>t.BackColor==Color.FromArgb(22,33,50)),"DIAGNOSTICS_THEME"); 
                        // Hosted runner clipboard only. Do not read pre-existing clipboard content.
                        bool clipReady=false;
                        try{
                            if(!Clipboard.ContainsText()&&!Clipboard.ContainsImage()&&!Clipboard.ContainsFileDropList()){
                                Clipboard.SetText("synthetic QA clipboard marker");
                                clipReady=Clipboard.GetText(TextDataFormat.UnicodeText)=="synthetic QA clipboard marker";
                                clipboardReason=clipReady?"READY":"HOSTED_CLIPBOARD_UNAVAILABLE";
                            }else clipboardReason="HOSTED_CLIPBOARD_NOT_EMPTY";
                        }catch(System.Runtime.InteropServices.ExternalException){clipboardReason="HOSTED_CLIPBOARD_UNAVAILABLE";}
                        var integrity=Named(dialog,"DiagnosticsSettingsPanel");
                        var logs=Named(dialog,"GameLogSettingsPanel");
                        tabs.SelectedIndex=0;
                        foreach(var size in new[]{dialog.MinimumSize,new Size(960,720),new Size(1280,850)})
                        {
                            dialog.Size=size;Pump();
                            Require(Named(integrity,"DiagnosticReport").Height>=90&&Named(integrity,"DiagnosticChoose").Height>=36,"INTEGRITY_LAYOUT");
                        }
                        Call(integrity,"SelectFolder",fixture);
                        var scan=(Task)Call(integrity,"ScanSelectedAsync");await scan;
                        Require(Text(integrity,"DiagnosticReport").Contains("DIFFERENT")&&((TextBox)Named(integrity,"DiagnosticReport")).ReadOnly,"ACTUAL_INTEGRITY_REPORT");
                        if(clipReady){
                            ((Button)Named(integrity,"DiagnosticCopy")).PerformClick();
                            Require(Clipboard.GetText(TextDataFormat.UnicodeText)==Text(integrity,"DiagnosticReport"),"ACTUAL_INTEGRITY_COPY_EXACT");
                            Clipboard.SetText("synthetic QA clipboard marker");
                        }
                        tabs.SelectedIndex=1;Pump();
                        foreach(var size in new[]{dialog.MinimumSize,new Size(960,720),new Size(1280,850)})
                        {
                            dialog.Size=size;Pump();
                            Require(Named(logs,"GameLogReport").Height>=90,"LOG_LAYOUT");
                        }
                        Call(logs,"SelectLog",log);
                        var analysis=(Task)Call(logs,"AnalyzeSelectedAsync");await analysis;
                        Require(Text(logs,"GameLogReport").Contains("VK_ERROR_DEVICE_LOST")&&((TextBox)Named(logs,"GameLogReport")).ReadOnly,"ACTUAL_LOG_FIRST_ACTIONABLE_REPORT");
                        if(clipReady){
                            ((Button)Named(logs,"GameLogCopy")).PerformClick();
                            Require(Clipboard.GetText(TextDataFormat.UnicodeText)==Text(logs,"GameLogReport"),"ACTUAL_LOG_COPY_EXACT");
                            Clipboard.Clear();clipboardTested=true;clipboardReason="TWO_SYNTHETIC_REPORTS_EXACT";
                        }
                        Require(pins.SequenceEqual(new[]{Sha(x),Sha(y),Sha(log)}),"SYNTHETIC_FILES_UNCHANGED");
                        modalOk=true;
                    }
                    catch(Exception ex){modalFailure=ex is InvalidOperationException?ex.Message:"DIALOG_TEST_EXCEPTION";}
                    finally{dialog.Close();}
                };
                timer.Start();button.PerformClick();timer.Stop();
                Require(modalOk,modalFailure??"DIALOG_NOT_OPENED");
                Require(update.Visible,"ORIGINAL_SETTINGS_UNCHANGED_AFTER_DIAGNOSTICS");
            }
            code="NORMAL_CLOSE";
            form.Close();Pump();Require(form.IsDisposed||!form.Visible,"NORMAL_CLOSE_FAILED");
            File.WriteAllText(result,JsonSerializer.Serialize(new{mode,actual_mainform=true,actual_general_settings_button=true,
                existing_library_graphics_addons_navigation=true,existing_language_and_update_controls=true,
                diagnostic_button=diagnostics,diagnostic_dialog_fixture_tests=mode=="candidate",clipboard_tested=clipboardTested,clipboard_reason=clipboardReason,normal_close=true,
                game_launch=false,updater_launch=false,source_or_values_emitted=false}),new UTF8Encoding(false));
            return 0;
        }
        catch(Exception ex)
        {
            // Fixed gate names only; never output original source, paths or values.
            var failure=ex is InvalidOperationException && System.Text.RegularExpressions.Regex.IsMatch(ex.Message,"^[A-Z0-9_]+$")?ex.Message:code+"_"+ex.GetType().Name;
            File.WriteAllText(result,JsonSerializer.Serialize(new{mode,failure}),new UTF8Encoding(false));
            return 82;
        }
    }
}
