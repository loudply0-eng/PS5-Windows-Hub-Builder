using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SyntheticDesktopLifecycle;

internal static class Program
{
    static int assertions;
    static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS: " + message);
        assertions++;
    }
    static async Task WaitFor(Func<bool> ready, string label)
    {
        for (var i=0; i<500; i++)
        {
            if (ready()) return;
            await Task.Delay(10);
        }
        throw new TimeoutException(label);
    }

    [STAThread]
    static int Main()
    {
        if (!OperatingSystem.IsWindows()) return 2;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var view = new Form { Text="Synthetic lifecycle test", ShowInTaskbar=false,
            Opacity=0, Width=280, Height=140 };
        using var trigger = new Button { Text="Synthetic action", Dock=DockStyle.Top };
        view.Controls.Add(trigger);
        using var clock = new System.Windows.Forms.Timer { Interval=30 };
        using var watchdog = new System.Windows.Forms.Timer { Interval=30000 };
        var host = new ToyHost(view, trigger, clock);
        Exception? failed=null;
        bool closeCase=false;
        host.Connect();
        Assert(clock.Enabled, "automatic preference starts timer");

        view.Shown += async (_,_) =>
        {
            try
            {
                await WaitFor(()=>host.Checks==1 && host.Pending, "startup");
                Assert(trigger.Visible && !trigger.Enabled, "menu visible and blocked while a check is pending");
                trigger.PerformClick();
                Assert(host.Checks==1, "disabled click cannot overlap startup check");
                host.Automatic=false;
                host.RefreshPreference();
                await WaitFor(()=>host.Cancelled==1 && trigger.Enabled, "preference cancellation");
                Assert(!clock.Enabled && host.Approvals==0 && host.Actions==0,
                    "preference off cancels automatic operation without action");
                host.BlockReads=false;
                host.AllowConsent=false;
                trigger.PerformClick();
                await WaitFor(()=>host.Approvals==1 && trigger.Enabled, "declined manual");
                Assert(host.Actions==0 && host.Releases==0, "declined manual action does nothing");

                host.Busy=true;
                var before=host.Checks;
                trigger.PerformClick();
                await WaitFor(()=>host.Checks>before && trigger.Enabled, "busy manual");
                Assert(host.Approvals==1 && host.Actions==0, "busy state blocks before consent");
                host.Busy=false;
                host.AllowConsent=true;
                host.BecomeBusyDuringConsent=true;
                trigger.PerformClick();
                await WaitFor(()=>host.Approvals==2 && trigger.Enabled, "changed consent state");
                Assert(host.Actions==0, "busy state changed during consent blocks action");
                host.Busy=false;
                host.BecomeBusyDuringConsent=false;
                host.GrantLease=false;
                trigger.PerformClick();
                await WaitFor(()=>host.Approvals==3 && trigger.Enabled, "lease denied");
                Assert(host.Actions==0, "absence of exclusive lease blocks action");
                host.GrantLease=true;
                trigger.PerformClick();
                await WaitFor(()=>host.Actions==1 && trigger.Enabled, "successful synthetic action");
                Assert(host.UsedLease && !host.LeaseHeld && host.Releases==1,
                    "manual confirmed idle action runs once under a released lease");

                before=host.Checks;
                host.Automatic=true;
                host.RefreshPreference();
                await WaitFor(()=>host.Checks>before && host.Notifications>0, "timer check");
                host.Automatic=false;
                host.RefreshPreference();
                await WaitFor(()=>trigger.Enabled, "timer completed");
                Assert(host.Actions==1 && host.Approvals==4 && !clock.Enabled,
                    "actual timer tick produces only notification, not action or consent");

                host.BlockReads=true;
                closeCase=true;
                before=host.Checks;
                host.Automatic=true;
                host.RefreshPreference();
                await WaitFor(()=>host.Checks>before && host.Pending, "close with operation active");
                view.Close();
            }
            catch (Exception e) { failed=e; view.Close(); }
        };
        watchdog.Tick+=(_,_)=>{failed=new TimeoutException("message pump watchdog");watchdog.Stop();view.Close();};
        watchdog.Start();
        Application.Run(view);
        watchdog.Stop();
        if(failed is not null)throw new InvalidOperationException("Synthetic GUI test failed",failed);
        Assert(closeCase && host.CancelObservedOnClose && !clock.Enabled, "closing the form interrupts pending work and stops timer");
        Assert(host.Actions==1, "no automatic synthetic action was executed");
        Console.WriteLine("SYNTHETIC_WINDOWS_MESSAGE_PUMP_PASS assertions="+assertions);
        return 0;
    }

    // A toy state machine written only for this test. It performs no external operations.
    sealed class ToyHost
    {
        readonly Form view;
        readonly Button button;
        readonly System.Windows.Forms.Timer clock;
        CancellationTokenSource? running;
        bool automaticOperation, closing;
        public bool Automatic=true, BlockReads=true, AllowConsent, Busy, BecomeBusyDuringConsent, GrantLease=true;
        public int Checks, Cancelled, Approvals, Actions, Releases, Notifications;
        public bool UsedLease, LeaseHeld, CancelObservedOnClose;
        public bool Pending=>running is not null;
        public ToyHost(Form view,Button button,System.Windows.Forms.Timer clock)
        {this.view=view;this.button=button;this.clock=clock;}

        public void Connect()
        {
            view.Shown+=async (_,_)=>await Begin(true);
            clock.Tick+=async (_,_)=>await Begin(true);
            button.Click+=async (_,_)=>await Begin(false);
            view.FormClosing+=(_,_)=>{closing=true;clock.Stop();running?.Cancel();};
            RefreshPreference();
        }

        public void RefreshPreference()
        {
            if(closing)return;
            if(Automatic)clock.Start();
            else {clock.Stop();if(automaticOperation)running?.Cancel();}
            button.Enabled=running is null;
        }

        async Task Begin(bool scheduled)
        {
            if(closing||running!=null||(scheduled&&!Automatic))return;
            using var cts=new CancellationTokenSource();
            running=cts;automaticOperation=scheduled;button.Enabled=false;
            using var marker=cts.Token.Register(()=>{if(closing)CancelObservedOnClose=true;});
            try
            {
                Checks++;
                if(BlockReads)await Task.Delay(Timeout.Infinite,cts.Token);
                else await Task.Yield();
                cts.Token.ThrowIfCancellationRequested();
                if(closing)return;
                if(scheduled)
                {
                    if(Automatic)Notifications++;
                    return;
                }
                if(Busy)return;
                Approvals++;
                if(BecomeBusyDuringConsent)Busy=true;
                if(!AllowConsent||Busy||closing||!GrantLease||LeaseHeld)return;
                LeaseHeld=true;
                try
                {
                    cts.Token.ThrowIfCancellationRequested();
                    if(Busy||closing)return;
                    UsedLease=LeaseHeld;
                    Actions++;
                }
                finally{LeaseHeld=false;Releases++;}
            }
            catch(OperationCanceledException){Cancelled++;}
            finally
            {
                running=null;automaticOperation=false;
                if(!closing)RefreshPreference();
            }
        }
    }
}
