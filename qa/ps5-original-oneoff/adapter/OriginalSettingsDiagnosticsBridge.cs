using System;
using System.Drawing;
using System.Windows.Forms;

namespace PS5WindowsHub;

// In-app Settings entry (no separate executable). Existing original settings stay in place.
// The two panels perform only owner-selected local file/hash and bounded log reads.
internal static class OriginalSettingsDiagnosticsBridge
{
    internal static Button AddTo(FlowLayoutPanel settings, Form owner)
    {
        if(settings is null || owner is null)throw new ArgumentNullException();
        foreach(Control item in settings.Controls)
            if(item.Name=="OriginalHubDiagnostics")throw new InvalidOperationException("Diagnostics already attached.");
        var button=new Button {
            Name="OriginalHubDiagnostics",Text="فحص البرنامج وسجل اللعبة / Diagnostics",
            AutoSize=true,MinimumSize=new Size(320,48),Font=new Font("Segoe UI",10.5f,FontStyle.Bold),
            FlatStyle=FlatStyle.Flat,Margin=new Padding(3,8,3,8),UseVisualStyleBackColor=false,
            ForeColor=PreviewTheme.Text,BackColor=PreviewTheme.Primary
        };
        button.Click+=(_,_)=>{using var window=CreateDialog();window.ShowDialog(owner);};
        settings.Controls.Add(button);
        return button;
    }

    internal static Form CreateDialog(DiagnosticBaseline? baseline=null)
    {
        var dialog=new Form {
            Name="OriginalHubDiagnosticsDialog",Text="تشخيص PS5 Windows Hub | Diagnostics",
            StartPosition=FormStartPosition.CenterParent,Size=new Size(960,720),MinimumSize=new Size(760,560),
            BackColor=PreviewTheme.Canvas,ForeColor=PreviewTheme.Text,
            RightToLeft=RightToLeft.Yes,RightToLeftLayout=true,ShowInTaskbar=false,MinimizeBox=false
        };
        var tabs=new TabControl {Name="OriginalDiagnosticsTabs",Dock=DockStyle.Fill,Font=new Font("Segoe UI",11f),
            Padding=new Point(16,8),RightToLeft=RightToLeft.Yes,RightToLeftLayout=true};
        var integrity=new TabPage("سلامة الملفات / Integrity"){BackColor=PreviewTheme.Surface,Padding=new Padding(8)};
        var filePanel=new DiagnosticsSettingsPanel(baseline){Dock=DockStyle.Fill};
        integrity.Controls.Add(filePanel);
        var logs=new TabPage("تحليل سجل اللعبة / Logs"){BackColor=PreviewTheme.Surface,Padding=new Padding(8)};
        logs.Controls.Add(new GameLogSettingsPanel{Dock=DockStyle.Fill});
        tabs.TabPages.Add(integrity);tabs.TabPages.Add(logs);
        dialog.Controls.Add(tabs);
        return dialog;
    }
}
