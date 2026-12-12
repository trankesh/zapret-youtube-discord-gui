using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace ZapretDesktop
{
    internal static class ProfileReset
    {
        internal static Settings Commit(string data,Settings previous,Action disableStartup)
        {
            // A new bundle directory keeps saved routes, filters and replaced files out of the new profile.
            // Keep recovery references for system changes which resetting the GUI does not undo.
            var clean=new Settings {
                Root="",BundleProfile=Guid.NewGuid().ToString("N"),AccentColor=AccentTheme.Default,
                DnsBackup=previous.DnsBackup,DnsBackupHistory=previous.DnsBackupHistory,HostsReceipt=previous.HostsReceipt
            };
            string folder=Path.Combine(data,"backups","reset-"+clean.BundleProfile);
            Directory.CreateDirectory(folder);
            string prefs=Path.Combine(data,"settings.json"), oldPrefs=Path.Combine(folder,"settings.json");
            string vpn=Path.Combine(data,"vpn.dat"), oldVpn=Path.Combine(folder,"vpn.dat");
            string staged=Path.Combine(folder,"defaults.json");
            File.WriteAllText(staged,new JavaScriptSerializer().Serialize(clean),new UTF8Encoding(false));
            bool hadPrefs=File.Exists(prefs),swapped=false,moved=false;
            try {
                if (File.Exists(vpn)) { File.Move(vpn,oldVpn); moved=true; }
                if (hadPrefs) File.Replace(staged,prefs,oldPrefs); else File.Move(staged,prefs);
                swapped=true;
                disableStartup();
                return clean;
            } catch {
                try {
                    if (swapped && hadPrefs) File.Replace(oldPrefs,prefs,null);
                    else if (swapped) File.Move(prefs,staged);
                } finally { if (moved) File.Move(oldVpn,vpn); }
                throw;
            }
        }
    }

    public sealed partial class Shell
    {
        Window ResetSurface()
        {
            var body=Stack(Text("Откроется мастер первого запуска. Текущее подключение приложения будет остановлено.",16,null));
            Gap(body,16);
            body.Children.Add(Card(Stack(Label("ЧТО СБРОСИТСЯ"),
                Text("Режим, стратегия, оформление, автозапуск, подписки и серверы VPN.",15,null),
                new Border {Height=10},Text("Встроенный набор начнёт работу с исходными маршрутами, фильтрами и пакетами.",14,Muted))));
            Gap(body,12);
            body.Children.Add(Card(Stack(Label("ЧТО СОХРАНИТСЯ"),
                Text("Копия настроек и зашифрованных подписок останется в папке данных. Старые наборы Flowseal, системные DNS и hosts не изменятся.",15,null),
                new Border {Height=10},Text("При повторном выборе старой папки вернутся правила из неё.",14,Muted))));
            Window dialog=null;
            var cancel=Button("Отмена",()=>dialog.DialogResult=false,false,false);
            cancel.IsCancel=true; cancel.IsDefault=true;
            var confirm=Button("Сбросить",()=>dialog.DialogResult=true,false,false);
            confirm.Foreground=Color("#FFB4AB");
            dialog=Surface("Начать заново?",body,ButtonGrid(2,cancel,confirm));
            return dialog;
        }

        void RequestReset()
        {
            if (preview || busy || SweepLocked || ResetSurface().ShowDialog()!=true) return;
            var ignored=Guard(ResetProfile,true);
        }

        async Task ResetProfile(CancellationToken token)
        {
            Engine.RequireAdmin();
            string exe=ApplicationPaths.SourceExecutable;
            bool scheduled=AutoStart.Enabled(exe);
            if (AutoStart.ReadError!=null) throw new InvalidOperationException("Не удалось проверить автозапуск. "+AutoStart.ReadError);
            var record=scheduled ? AutoStart.ReadRecord() : null;
            if (record!=null && !AutoStart.SamePath(record.Data,data)) scheduled=false;
            bool own=Engine.ServiceMatches(Root);
            ClearCombinedSession();
            if (engine.Running) engine.Stop();
            if (own && Engine.ServiceState()=="Running") await Engine.ServiceAction(Root,"stop",token);
            vpn.Stop();
            token.ThrowIfCancellationRequested();
            bool legacy=own && AutoStart.BypassEnabled(Root);
            if (legacy) await Engine.RunTool("sc.exe",new[]{"config","zapret","start=","demand"},token);
            Settings clean=null;
            Exception failure=null;
            try {
                clean=ProfileReset.Commit(data,settings,()=>{ if (scheduled) AutoStart.Set(exe,false); });
            } catch (Exception error) { failure=error; }
            if (failure!=null) {
                if (legacy && Engine.ServiceMatches(Root))
                    await Engine.RunTool("sc.exe",new[]{"config","zapret","start=","auto"},CancellationToken.None);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }
            UseCleanProfile(clean);
        }

        internal void PreviewResetFlow()
        {
            if (!preview) throw new InvalidOperationException();
            settings.AdvancedMode=true; settings.ConnectionMode="Both";
            testSelection.Add("general");
            var folder=Path.Combine(data,"reset-test-"+Guid.NewGuid().ToString("N"));
            UseCleanProfile(ProfileReset.Commit(folder,settings,()=>{}));
            if (!setupVisible || setupStep!=1 || settings.SetupVersion!=0 || Ready || settings.AdvancedMode ||
                vpnProfiles.Sources.Count!=0 || testSelection.Count!=0 || ChosenMode!="Zapret" || settings.AccentColor!=AccentTheme.Default)
                throw new InvalidOperationException("Сброс настроек не вернул мастер первого запуска.");
        }
        void UseCleanProfile(Settings clean)
        {
            StopSetupCheck(); CancelLatency();
            settings=clean; vpnProfiles=new VpnProfiles(); latencies.Clear();
            vpnError=vpnNotice=startupHint=null;
            testSelection.Clear(); results.Clear(); pendingRows.Clear(); pendingTest=null;
            testStatus="Проверка ещё не запускалась"; sweepTotal=sweepStep=targetCount=0;
            hostsRemote=ipsetRemote=null; hostsPlan=null; ipsetCurrent=false;
            hostsNote=ipsetNote="Ещё не проверяли";
            checkedBundleRoot=notifiedBundleRoot=null; bundleProblem=Bundle.RuntimeProblem(Root);
            guiRelease=null; guiUpdateMessage=null;
            settingsTab=SettingsTab.App;
            Reload();
            ApplyAccent(AccentTheme.Default,true);
        }
    }
}
