using System.Diagnostics;
using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace PS5WindowsHub;

internal sealed record QaFile(string path, long size, string sha256);
internal sealed record QaInventory(QaFile[] files);

internal sealed record SandboxRuntimeConfig(string EngineRoot, string InventoryPath, string InventorySha, string GameRoot)
{
    internal string? StateShadowPin { get; init; }
    internal bool OriginalOfflineVerification { get; init; }
    internal static SandboxRuntimeConfig? Parse(string[] args)
    {
        if (args.Length < 5 || args.Length > 8 || args[0] != "--qa-sandbox" ||
            !string.Equals(Environment.UserName, "WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase)) return null;
        var engine = Path.GetFullPath(args[1]);
        var inventory = Path.GetFullPath(args[2]);
        var games = Path.GetFullPath(args[4]);
        if (!SandboxRuntimeGuard.Within(@"C:\QARuntime", engine) ||
            !SandboxRuntimeGuard.Within(@"C:\KytyInput", inventory) ||
            !(SandboxRuntimeGuard.Within(@"C:\Inputs", games) || SandboxRuntimeGuard.Within(@"C:\QAGames", games))) return null;
        if (args[3].Length != 64 || !args[3].All(Uri.IsHexDigit)) return null;
        string? statePin = null;
        bool originalOffline=false;
        for(int i=5;i<args.Length;i++)
        {
            if(args[i]=="--state-shadow-pin" && statePin is null && i+1<args.Length)
            {
                var pin=args[++i];if(pin.Length!=64||!pin.All(Uri.IsHexDigit))return null;
                statePin=pin.ToLowerInvariant();
            }
            else if(args[i]=="--original-update-offline"&&!originalOffline)originalOffline=true;
            else return null;
        }
        return new(engine, inventory, args[3].ToLowerInvariant(), games) { StateShadowPin=statePin,OriginalOfflineVerification=originalOffline };
    }
}

internal static class SandboxRuntimeGuard
{
    internal static bool Within(string root, string path)
    {
        if (!Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(path)) return false;
        string r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string p = Path.GetFullPath(path);
        return p.Equals(r, StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static void Physical(string path)
    {
        var full = Path.GetFullPath(path);
        var volume = Path.GetPathRoot(full);
        if (volume is null || volume.Length != 3 || volume[1] != ':' || volume[2] != Path.DirectorySeparatorChar)
            throw new InvalidDataException("Local physical path required.");
        var attributes = File.GetAttributes(full);
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked paths rejected.");
        for (var dir = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(full) : new FileInfo(full).Directory;
             dir is not null; dir = dir.Parent)
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked ancestors rejected.");
    }

    internal static IReadOnlyDictionary<string, QaFile> VerifyEngine(SandboxRuntimeConfig cfg)
    {
        Physical(cfg.EngineRoot); Physical(cfg.InventoryPath);
        var info = new FileInfo(cfg.InventoryPath);
        if (info.Length <= 0 || info.Length > 1024*1024) throw new InvalidDataException("Inventory size invalid.");
        var raw = File.ReadAllBytes(cfg.InventoryPath);
        if (!Convert.ToHexString(SHA256.HashData(raw)).Equals(cfg.InventorySha, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("Inventory pin mismatch.");
        var inventory = JsonSerializer.Deserialize<QaInventory>(raw) ?? throw new InvalidDataException("Inventory empty.");
        if (inventory.files is null || inventory.files.Length is <= 0 or > 2000) throw new InvalidDataException("Inventory count invalid.");
        var expected = new Dictionary<string, QaFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in inventory.files)
        {
            if (string.IsNullOrWhiteSpace(item.path) || item.path.Contains(':') || item.path.Contains('\\') ||
                item.path.Split('/').Any(s => s is "" or "." or "..") || item.sha256.Length != 64 ||
                !item.sha256.All(Uri.IsHexDigit) || item.size < 0 ||
                !expected.TryAdd(item.path, item)) throw new InvalidDataException("Inventory entry invalid.");
        }
        if (!expected.ContainsKey(KytyEngineLauncher.EmulatorExecutableName)) throw new InvalidDataException("Engine executable absent from inventory.");
        var remaining = new HashSet<string>(expected.Keys, StringComparer.OrdinalIgnoreCase);
        var queue = new Stack<string>();
        queue.Push(cfg.EngineRoot);
        long total = 0;
        while (queue.TryPop(out var dir))
        {
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                Physical(d);
                // Generated engine data is not part of the approved runtime, and never loaded from host.
                queue.Push(d);
            }
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                Physical(file);
                var relative = Path.GetRelativePath(cfg.EngineRoot, file).Replace('\\','/');
                if (!expected.TryGetValue(relative, out var item) || !remaining.Remove(relative))
                    throw new InvalidDataException("Unexpected file in staged runtime.");
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 128*1024, FileOptions.SequentialScan);
                total = checked(total + stream.Length);
                if (total > 4L*1024*1024*1024 || stream.Length != item.size ||
                    !Convert.ToHexString(SHA256.HashData(stream)).Equals(item.sha256, StringComparison.OrdinalIgnoreCase))
                    throw new CryptographicException("Staged runtime file mismatch.");
            }
        }
        if (remaining.Count != 0) throw new InvalidDataException("Runtime files missing.");
        return expected;
    }

    internal static string ValidateGame(SandboxRuntimeConfig cfg, string path)
    {
        if (!Within(cfg.GameRoot, path)) throw new InvalidDataException("Game is outside the approved Sandbox input folder.");
        Physical(path);
        var game = KytyEngineLauncher.ValidateGameInput(path);
        if (Directory.Exists(game)) Physical(Path.Combine(game, "eboot.bin"));
        return game;
    }

    internal static ProcessStartInfo PrepareLaunch(SandboxRuntimeConfig cfg, string path)
    {
        VerifyEngine(cfg);
        return KytyEngineLauncher.CreateStartInfo(cfg.EngineRoot, ValidateGame(cfg, path));
    }
}

internal sealed record SandboxFeedReceipt(string Version, long Bytes, string Sha256);

internal static class SandboxUpdateTest
{
    internal static SandboxFeedReceipt Check(byte[] manifest, string signature, string publicKey, byte[] package, string installed)
    {
        if (string.Equals(publicKey, UpdateTrust.PublicKeyBase64, StringComparison.Ordinal))
            throw new CryptographicException("Production key is not accepted by Sandbox test feed.");
        var result = SignedUpdateManifest.Verify(manifest, signature, publicKey, installed);
        if (result.SizeBytes != package.LongLength ||
            !Convert.ToHexString(SHA256.HashData(package)).Equals(result.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("QA package digest mismatch.");
        return new(result.Version, result.SizeBytes, result.Sha256);
    }

    internal static (byte[] manifest, string signature, string publicKey, byte[] package) CreateFixture()
    {
        // Synthetic local QA feed: never fetches the URL and contains no installer or actual release.
        var package = Encoding.UTF8.GetBytes("PS5 SANDBOX QA PACKAGE — synthetic data only");
        var data = JsonSerializer.SerializeToUtf8Bytes(new SignedUpdateManifest.Manifest
        {
            Version = "0.1.2", MinimumSupportedVersion = "0.1.1", AssetName = "PS5-Windows-Hub-0.1.2.zip",
            AssetUrl = "https://github.com/loudply0-eng/PS5-Windows-Hub-Builder/releases/download/v0.1.2/PS5-Windows-Hub-0.1.2.zip",
            SizeBytes = package.Length, Sha256 = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant(),
            ReleaseNotes = "QA only. Synthetic data, no install."
        });
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (data, Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)),
            Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), package);
    }
}

internal sealed class SandboxGamesPage : UserControl
{
    private readonly SandboxRuntimeConfig? config;
    private readonly ListBox library = new() { Name = "SandboxLibrary", Dock = DockStyle.Fill, BackColor = PreviewTheme.Field,
        ForeColor = PreviewTheme.Text, Font = new Font("Segoe UI", 11F), HorizontalScrollbar = true, RightToLeft = RightToLeft.No };
    private readonly Label status = new() { Name = "SandboxEngineStatus", Dock = DockStyle.Fill, ForeColor = PreviewTheme.Muted,
        Font = new Font("Segoe UI", 10.5F), TextAlign = ContentAlignment.MiddleRight };
    private readonly PreviewReadableButton add = new() { Name = "LibraryAdd", Text = "إضافة لعبة / ملف" };
    private readonly PreviewReadableButton remove = new() { Name = "LibraryRemove", Text = "إزالة من القائمة" };
    private readonly PreviewReadableButton check = new() { Name = "EngineCheck", Text = "فحص المحرك" };
    private readonly PreviewReadableButton launch = new() { Name = "EngineLaunch", Text = "تشغيل Kyty" };
    private readonly PreviewReadableButton stop = new() { Name = "EngineStop", Text = "إيقاف المحرك" };
    private Process? process;
    private readonly GuestLibraryWorkingStore? workingStore;
    private bool storageBlocked;
    private bool ready;
    private bool busy;

    internal SandboxGamesPage(SandboxRuntimeConfig? config, GuestLibraryWorkingStore? syntheticTestStore = null)
    {
        this.config = config;
        workingStore=syntheticTestStore;
        if(config?.StateShadowPin is not null && workingStore is null)
        {
            try { workingStore=GuestLibraryWorkingStore.OpenGuest(config); }
            catch { storageBlocked=true; }
        }
        if(workingStore is not null)foreach(var entry in workingStore.Entries)library.Items.Add(entry);
        Name = "SandboxGamesPage";
        BackColor = PreviewTheme.Surface; RightToLeft = RightToLeft.Yes;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 6, Padding = new Padding(18,12,18,16), BackColor = PreviewTheme.Surface };
        for (int i=0;i<3;i++) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,56));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,56));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,56));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
        void Wide(Control c, int row) { layout.Controls.Add(c,0,row);layout.SetColumnSpan(c,3); }
        Wide(new Label { Name = "SandboxLibraryTitle", Text = "مكتبة الألعاب", Dock = DockStyle.Fill, ForeColor = PreviewTheme.Text,
            Font = new Font("Segoe UI",18F,FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight },0);
        Wide(new Label { Name = "SandboxLibrarySubtitle", Text = "حفظ القائمة في نسخة Sandbox فقط عند تفعيلها. Kyty مشروط بفحص المحرك؛ AnyPS5 غير متاح. ملف الاختبار PKG مرجع فقط.",
            Dock = DockStyle.Fill, ForeColor = PreviewTheme.Muted, Font = new Font("Segoe UI",11F), TextAlign = ContentAlignment.MiddleRight },1);
        Style(add); Style(remove); Style(check); Style(launch,true); Style(stop);
        layout.Controls.Add(add,0,2); layout.Controls.Add(remove,1,2); layout.Controls.Add(check,2,2);
        Wide(library,3);
        layout.Controls.Add(launch,0,4); layout.Controls.Add(stop,1,4);
        Wide(status,5); Controls.Add(layout);
        status.Text = storageBlocked ? "تعذّر فتح نسخة المكتبة المعزولة؛ لم تُعدّل البيانات." :
            workingStore is not null ? "تم تحميل القائمة من نسخة اختبار منفصلة؛ لا تعديل على المصدر." :
            config is null ? "لم يتم تفعيل مدخلات Sandbox الموثوقة؛ التشغيل معطّل." : "افحص نسخة المحرك المحلية للتحقق من جميع الملفات.";
        add.Click += (_,_) =>
        {
            if (config is null) return;
            using var dialog = new OpenFileDialog { Filter = workingStore is null ? "Kyty game input (*.elf;*.zar;eboot.bin)|*.elf;*.zar;eboot.bin" : "Sandbox references (*.pkg;*.elf;*.zar;eboot.bin)|*.pkg;*.elf;*.zar;eboot.bin", CheckFileExists = true, Multiselect = false,
                InitialDirectory = config.GameRoot, Title = "اختيار ملف لعبة من مدخلات الاختبار" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                try { Import(dialog.FileName); } catch (Exception ex) { status.Text = "رفضت إضافة اللعبة: " + ex.Message; }
        };
        remove.Click += (_,_) => { try { RemoveSelected(); } catch { status.Text="تعذّر حفظ حذف المرجع؛ القائمة لم تتغير."; } };
        check.Click += async (_,_) => await CheckEngineAsync();
        launch.Click += async (_,_) => await LaunchSelectedAsync();
        stop.Click += (_,_) => { try { process?.CloseMainWindow(); } catch { } };
        library.SelectedIndexChanged += (_,_) => RefreshActions();
        Disposed += (_,_) => { process?.Dispose(); process = null; };
        RefreshActions();
    }

    private static void Style(Button b, bool primary = false)
    {
        b.Dock = DockStyle.Fill; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.BorderColor = primary ? PreviewTheme.Accent : PreviewTheme.Border;
        b.ForeColor = PreviewTheme.Text; b.BackColor = primary ? PreviewTheme.Primary : PreviewTheme.Secondary;
        b.Font = new Font("Segoe UI",10.5F,FontStyle.Bold); b.Margin = new Padding(4);
        b.MinimumSize = new Size(0,40); b.UseVisualStyleBackColor = false;
    }

    internal int LibraryCount => library.Items.Count;
    internal bool LaunchEnabled => launch.Enabled;
    internal void SelectReferenceForQa(int index)=>library.SelectedIndex=index;
    internal void Import(string path)
    {
        if (config is null) throw new InvalidOperationException("Sandbox inputs unavailable.");
        if(storageBlocked)throw new InvalidOperationException("Synthetic storage verification failed.");
        var item = workingStore is null ? SandboxRuntimeGuard.ValidateGame(config,path) : GuestLibraryWorkingStore.ValidateReference(config,path);
        if (!library.Items.Cast<string>().Contains(item, StringComparer.OrdinalIgnoreCase))
        {
            workingStore?.Save(library.Items.Cast<string>().Append(item));
            library.Items.Add(item);
            if(workingStore is not null) status.Text="تم حفظ المرجع في نسخة الاختبار فقط.";
        }
        library.SelectedItem = item;
        RefreshActions();
    }
    internal void RemoveSelected()
    {
        if(storageBlocked)throw new InvalidOperationException("Synthetic storage verification failed.");
        if(library.SelectedIndex>=0)
        {
            var index=library.SelectedIndex;
            workingStore?.Save(library.Items.Cast<string>().Where((_,i)=>i!=index));
            library.Items.RemoveAt(index);
            if(workingStore is not null)status.Text="تم حذف المرجع من نسخة الاختبار؛ الملف محفوظ.";
        }
        RefreshActions();
    }
    internal async Task<bool> CheckEngineAsync()
    {
        if (config is null || busy) return false;
        busy = true; ready = false; RefreshActions();
        try
        {
            var files = await Task.Run(() => SandboxRuntimeGuard.VerifyEngine(config));
            ready = true; status.Text = $"المحرك مطابق: {files.Count} ملفاً. التشغيل متاح للمدخلات المصرح بها فقط.";
            return true;
        }
        catch (Exception ex) { status.Text = "فشل التحقق من المحرك: " + ex.Message; return false; }
        finally { busy = false; RefreshActions(); }
    }
    private async Task LaunchSelectedAsync()
    {
        if (!ready || busy || config is null || library.SelectedItem is not string game ||
            Path.GetExtension(game).Equals(".pkg",StringComparison.OrdinalIgnoreCase)) return;
        busy = true; RefreshActions();
        try
        {
            var start = await Task.Run(() => SandboxRuntimeGuard.PrepareLaunch(config, game));
            process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.Exited += (_,_) => { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(() => {
                status.Text = "انتهى المحرك؛ التشغيل الفعلي لا يثبت توافق اللعبة."; process?.Dispose(); process=null; RefreshActions();
            })); };
            if (!process.Start()) throw new InvalidOperationException("Engine did not start.");
            status.Text = "بدأ محرك Kyty في البيئة المعزولة؛ لا يُعد إثباتاً لتوافق اللعبة.";
        }
        catch (Exception ex) { process?.Dispose(); process = null; ready=false; status.Text = "تعذّر التشغيل: " + ex.Message; }
        finally { busy=false; RefreshActions(); }
    }
    private void RefreshActions()
    {
        add.Enabled = config is not null && !storageBlocked && !busy && process is null;
        remove.Enabled = !storageBlocked && !busy && process is null && library.SelectedIndex >= 0;
        check.Enabled = config is not null && !busy && process is null;
        launch.Enabled = ready && !busy && process is null && library.SelectedItem is string selected &&
            !Path.GetExtension(selected).Equals(".pkg",StringComparison.OrdinalIgnoreCase);
        stop.Enabled = process is not null && !busy;
    }
}

internal sealed class SandboxUpdatePage : UserControl
{
    private readonly TextBox report = new() { Name = "QaUpdateReport", Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
        ScrollBars = ScrollBars.Vertical, WordWrap = true, BackColor = PreviewTheme.Field, ForeColor = PreviewTheme.Text, Font = new Font("Segoe UI",11F),RightToLeft=RightToLeft.Yes };
    private readonly PreviewReadableButton check = new() { Name = "QaUpdateCheck", Text = "فحص حزمة الاختبار", Dock = DockStyle.Fill };
    private readonly PreviewReadableButton originalCheck=new(){Name="CheckOriginalOfflineUpdate",Text="فحص الحزمة الأصلية محلياً",Dock=DockStyle.Fill};
    private readonly bool originalEnabled;
    internal SandboxUpdatePage(bool enableOriginalOffline=false)
    {
        Name = "SandboxUpdatePage"; BackColor = PreviewTheme.Surface; RightToLeft = RightToLeft.Yes;
        originalEnabled=enableOriginalOffline&&string.Equals(Environment.UserName,"WDAGUtilityAccount",StringComparison.OrdinalIgnoreCase);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(18), BackColor = PreviewTheme.Surface };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute,72));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,56)); layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        void Wide(Control c,int row){layout.Controls.Add(c,0,row);layout.SetColumnSpan(c,2);}
        Wide(new Label { Name="QaUpdateTitle",Text="التحقق من حزم التحديث",Dock=DockStyle.Fill,ForeColor=PreviewTheme.Text,
            Font=new Font("Segoe UI",18F,FontStyle.Bold),TextAlign=ContentAlignment.MiddleRight },0);
        Wide(new Label { Name="QaUpdateSubtitle",Text="مساران منفصلان: حزمة اختبار بمفتاح مؤقت، أو الحزمة الأصلية 0.1.6 من ملفات Sandbox المحلية المصرح بها. لا تنزيل ولا تثبيت ولا اتصال بالقناة الرسمية.",
            Dock=DockStyle.Fill,ForeColor=PreviewTheme.Muted,Font=new Font("Segoe UI",11F),TextAlign=ContentAlignment.MiddleRight },1);
        foreach(var b in new Button[]{check,originalCheck}){
            b.FlatStyle=FlatStyle.Flat;b.BackColor=PreviewTheme.Primary;b.ForeColor=PreviewTheme.Text;b.Font=new Font("Segoe UI",10.5F,FontStyle.Bold);b.UseVisualStyleBackColor=false;
            b.FlatAppearance.BorderColor=PreviewTheme.Accent;b.Margin=new Padding(4);b.MinimumSize=new Size(0,40);
        }
        originalCheck.BackColor=PreviewTheme.Secondary;originalCheck.FlatAppearance.BorderColor=PreviewTheme.Border;
        originalCheck.Enabled=originalEnabled;
        layout.Controls.Add(check,0,2);layout.Controls.Add(originalCheck,1,2);Wide(report,3);Controls.Add(layout);
        report.Text=originalEnabled?"فحص القراءة فقط: ملفات الإصدار الأصلي في C:\\QaInputs، أو حزمة الاختبار المصطنعة.":"فحص التوقيع والحجم والبصمة لحزمة الاختبار فقط. قراءة الحزمة الأصلية تحتاج مدخلات Sandbox المصرح بها.";
        check.Click+=(_,_)=>RunCheck();
        originalCheck.Click+=async (_,_)=>{
            if(!originalEnabled)return;
            check.Enabled=originalCheck.Enabled=false;
            report.Text="جاري التحقق محلياً؛ لا تنزيل أو تثبيت...";
            try{
                var receipt=await Task.Run(OracleOriginalOfflineVerifier.VerifyOriginalGuestInputs);
                if(!IsDisposed&&!Disposing)ShowOriginal(receipt);
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException or ArgumentException or NotSupportedException)
            {if(!IsDisposed&&!Disposing)report.Text="رفض الحزمة أو تعذّر التحقق من المدخلات الأصلية. لم يتم تثبيت أي ملف.";}
            finally{if(!IsDisposed&&!Disposing){check.Enabled=true;originalCheck.Enabled=originalEnabled;}}
        };
    }
    internal SandboxFeedReceipt RunCheck()
    {
        var f=SandboxUpdateTest.CreateFixture();
        var result=SandboxUpdateTest.Check(f.manifest,f.signature,f.publicKey,f.package,"0.1.1");
        report.Text=$"نجح التحقق من بيان وحزمة الاختبار فقط.\r\nالإصدار التجريبي: {result.Version}\r\nالحجم: {result.Bytes} بايت\r\nSHA-256: {result.Sha256}\r\nلا تنزيل رسمي ولا تثبيت ولا تحديث للنسخة الأصلية.";
        return result;
    }
    private void ShowOriginal(OfflineUpdateReceipt result){
        report.Text=$"بيان الإصدار الأصلي {result.Metadata.Version}: توقيع موثّق بالمفتاح العام الأصلي.\r\n"
            +$"الحد الأدنى المدعوم: {result.Metadata.MinimumVersion}\r\n"
            +$"حجم الحزمة المعلن: {result.Metadata.Size} بايت\r\n"
            +(result.PackageVerified?$"الحزمة المحلية مطابقة: {result.VerifiedMemberCount}/2 ملفين موثّقين.\r\n":"البيان موثّق فقط؛ الحزمة لم تُفحص.\r\n")
            +"لا تنزيل رسمي ولا تثبيت ولا تحديث للنسخة الأصلية. هذا ليس اختبار ترقية.";
    }
    // CI uses exact public metadata bytes; never claims the package was checked without supplying it.
    internal OfflineUpdateReceipt ObserveOriginalMetadataForQa(byte[] manifest,byte[] signature){
        var result=OracleOriginalOfflineVerifier.VerifyOriginalMetadata(manifest,signature,"0.1.6");
        ShowOriginal(result);return result;
    }
    internal bool OriginalGuestCheckEnabled=>originalCheck.Enabled;
    internal string ReportText => report.Text;
}
