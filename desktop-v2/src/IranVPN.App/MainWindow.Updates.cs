using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using IranVPN.Core.Domain;
using IranVPN.Core.Updates;
using System.Diagnostics;
namespace IranVPN.App;
public sealed partial class MainWindow
{
    private readonly UpdateClient updates = new();
    private CancellationTokenSource? updaterCts;
    private DispatcherTimer? updaterTimer;
    private UpdateManifest? availableUpdate;
    private StagedUpdate? stagedUpdate;
    private TextBlock? updateNote;
    private Button? downloadUpdate, installUpdate;
    private string updateStatus = "";
    private bool updaterBusy;
    private bool UpdateIdle => _supervisor.Snapshot.Phase == ConnectionPhase.Disconnected;
    private string Tr(string en,string fa)=>S.IsRtl?fa:en;
    private void SetUpdateStatus(string text){updateStatus=text;if(updateNote!=null)updateNote.Text=text;if(downloadUpdate!=null)downloadUpdate.IsEnabled=availableUpdate!=null&&!updaterBusy;if(installUpdate!=null)installUpdate.IsEnabled=stagedUpdate!=null&&!updaterBusy;}
    private void InitUpdater()
    {
        updaterTimer=new DispatcherTimer{Interval=TimeSpan.FromHours(6)};
        updaterTimer.Tick+=async(_,_)=>{if(_vault.Data.Preferences.AutoCheckUpdates&&UpdateIdle)await CheckForUpdate(false);};
        updaterTimer.Start();
        Opened+=async(_,_)=>{await Task.Delay(5000);if(updaterTimer?.IsEnabled==true&&_vault.Data.Preferences.AutoCheckUpdates&&UpdateIdle)await CheckForUpdate(false);};
        _supervisor.SnapshotChanged+=snap=>{if(snap.Phase!=ConnectionPhase.Disconnected)Dispatcher.UIThread.Post(()=>updaterCts?.Cancel());};
        Closed+=(_,_)=>{updaterTimer?.Stop();updaterCts?.Cancel();updates.Dispose();};
    }
    private Control BuildUpdaterCard()
    {
        var p=_vault.Data.Preferences;
        var panel=new StackPanel{Spacing=7};
        panel.Children.Add(new TextBlock{Text=Tr("Software updates","به‌روزرسانی نرم‌افزار"),FontSize=14,FontWeight=FontWeight.Bold,Foreground=FgBrush});
        panel.Children.Add(MakeToggle(Tr("Automatically check for updates","بررسی خودکار به‌روزرسانی"),p.AutoCheckUpdates,v=>{_vault.Update(x=>x.Preferences.AutoCheckUpdates=v);if(!v)updaterCts?.Cancel();}));
        panel.Children.Add(MakeToggle(Tr("Automatically download verified updates","دانلود خودکار نسخه‌های تأییدشده"),p.AutoDownloadUpdates,v=>{_vault.Update(x=>x.Preferences.AutoDownloadUpdates=v);if(!v)updaterCts?.Cancel();}));
        panel.Children.Add(MakeToggle(Tr("Include pre-release versions","دریافت نسخه‌های آزمایشی"),p.IncludePrereleaseUpdates,v=>{_vault.Update(x=>x.Preferences.IncludePrereleaseUpdates=v);updaterCts?.Cancel();availableUpdate=null;stagedUpdate=null;SetUpdateStatus(Tr("Update channel changed. Check again.","کانال به‌روزرسانی تغییر کرد. دوباره بررسی کنید."));}));
        panel.Children.Add(new TextBlock{Text=Tr("Downloads are signature and SHA-256 verified. Installation requires your normal operating-system confirmation; disconnect the VPN first.","امضا و SHA-256 فایل دانلود بررسی می‌شود. نصب با تأیید معمول سیستم‌عامل و پس از قطع VPN انجام می‌شود."),Foreground=MutedBrush,TextWrapping=TextWrapping.Wrap,FontSize=11});
        updateNote=new TextBlock{Text=string.IsNullOrEmpty(updateStatus)?Tr("Ready to check.","آماده بررسی نسخه جدید."):updateStatus,Foreground=FgBrush,TextWrapping=TextWrapping.Wrap};panel.Children.Add(updateNote);
        panel.Children.Add(MakeSecondaryButton(Tr("Check now","بررسی اکنون"),async()=>await CheckForUpdate(true)));
        downloadUpdate=MakeSecondaryButton(Tr("Download verified update","دانلود نسخه تأییدشده"),async()=>await DownloadCandidate());downloadUpdate.IsEnabled=availableUpdate!=null&&!updaterBusy;panel.Children.Add(downloadUpdate);
        installUpdate=MakeAccentButton(Tr("Open installer folder","باز کردن پوشه نصب‌کننده"),async()=>await OpenStagedInstaller());installUpdate.IsEnabled=stagedUpdate!=null&&!updaterBusy;panel.Children.Add(installUpdate);
        return MakeCard(panel,padding:new Avalonia.Thickness(12,10));
    }
    private async Task CheckForUpdate(bool userInitiated)
    {
        if(updaterBusy)return;
        if(!UpdateIdle){if(userInitiated)SetUpdateStatus(Tr("Disconnect VPN before checking.","برای بررسی ابتدا VPN را قطع کنید."));return;}
        updaterBusy=true;updaterCts=new CancellationTokenSource();var ct=updaterCts.Token;
        try{SetUpdateStatus(Tr("Checking signed releases…","در حال بررسی نسخه‌های امضاشده…"));var result=await updates.CheckAsync(_vault.Data.Preferences.IncludePrereleaseUpdates,ct);ct.ThrowIfCancellationRequested();availableUpdate=result;stagedUpdate=null;if(result==null){SetUpdateStatus(Tr("You have the newest eligible version.","جدیدترین نسخه مجاز نصب است."));return;}SetUpdateStatus($"v{result.Version} · {Tr("Verified release available","نسخه تأییدشده آماده است")}");if(_vault.Data.Preferences.AutoDownloadUpdates&&UpdateIdle){SetUpdateStatus(Tr("Downloading verified update…","در حال دانلود نسخه تأییدشده…"));stagedUpdate=await updates.DownloadAsync(result,ct);ct.ThrowIfCancellationRequested();SetUpdateStatus($"v{result.Version} · {Tr("Verified installer ready. Open folder to install normally.","نصب‌کننده تأیید شد؛ برای نصب عادی پوشه را باز کنید.")}");if(!userInitiated)ShowToast(Tr("Verified software update is ready in Settings.","نسخه تأییدشده در تنظیمات آماده است."));}}
        catch(OperationCanceledException){SetUpdateStatus(Tr("Update check paused.","به‌روزرسانی متوقف شد."));}
        catch(Exception){SetUpdateStatus(Tr("Unable to verify a newer update. Nothing installed.","نسخه جدید قابل تأیید نبود؛ هیچ فایلی نصب نشد."));}
        finally{updaterBusy=false;updaterCts.Dispose();updaterCts=null;SetUpdateStatus(updateStatus);}
    }
    private async Task DownloadCandidate()
    {
        if(updaterBusy||availableUpdate==null)return;if(!UpdateIdle){SetUpdateStatus(Tr("Disconnect VPN before downloading.","برای دانلود ابتدا VPN را قطع کنید."));return;}
        updaterBusy=true;updaterCts=new CancellationTokenSource();var ct=updaterCts.Token;try{SetUpdateStatus(Tr("Downloading verified update…","در حال دانلود نسخه تأییدشده…"));stagedUpdate=await updates.DownloadAsync(availableUpdate,ct);ct.ThrowIfCancellationRequested();SetUpdateStatus(Tr("Verified installer ready. Open its folder to install normally.","نصب‌کننده تأیید شد؛ پوشه آن را برای نصب عادی باز کنید."));}catch(OperationCanceledException){SetUpdateStatus(Tr("Download paused.","دانلود متوقف شد."));}catch{SetUpdateStatus(Tr("Download verification failed. Nothing installed.","تأیید دانلود ناموفق بود؛ هیچ فایلی نصب نشد."));}finally{updaterBusy=false;updaterCts.Dispose();updaterCts=null;SetUpdateStatus(updateStatus);}
    }
    private async Task OpenStagedInstaller()
    {
        if(updaterBusy||stagedUpdate==null)return;if(!UpdateIdle){SetUpdateStatus(Tr("Disconnect VPN before installation.","قبل از نصب VPN را قطع کنید."));return;}
        var staged=stagedUpdate;updaterBusy=true;try{if(!await UpdateClient.VerifyFile(staged.Path,staged.Manifest.Asset,CancellationToken.None)){stagedUpdate=null;SetUpdateStatus(Tr("Installer verification failed. Download again.","تأیید نصب‌کننده ناموفق بود؛ دوباره دانلود کنید."));return;}if(!UpdateIdle)return;var dir=Path.GetDirectoryName(staged.Path)!;var info=new ProcessStartInfo{UseShellExecute=OperatingSystem.IsWindows(),FileName=OperatingSystem.IsWindows()?dir:OperatingSystem.IsMacOS()?"open":"xdg-open"};if(!OperatingSystem.IsWindows())info.ArgumentList.Add(dir);Process.Start(info);SetUpdateStatus(staged.Manifest.Asset.Name+" · "+Tr("Close IranVPN, then use the operating system installer. Do not bypass security warnings.","ایران VPN را ببندید و نصب‌کننده سیستم‌عامل را اجرا کنید؛ هشدارهای امنیتی را دور نزنید."));}catch{SetUpdateStatus(Tr("Could not open installer folder; use your file manager.","پوشه نصب‌کننده باز نشد؛ از مدیریت فایل استفاده کنید."));}finally{updaterBusy=false;SetUpdateStatus(updateStatus);}
    }
}
