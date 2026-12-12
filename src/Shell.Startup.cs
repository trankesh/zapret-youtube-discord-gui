using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ZapretDesktop
{
    internal static class ConnectionStart
    {
        internal static async Task<string> Run(string mode,bool zapretRunning,Func<Task> startVpn,Func<Task> startZapret,Action stopVpn,CancellationToken token=default(CancellationToken))
        {
            token.ThrowIfCancellationRequested();
            if (mode!="Vpn" && mode!="Zapret" && mode!="Both") throw new InvalidOperationException("Выбери режим на главной.");
            if (mode=="Vpn" && zapretRunning) throw new InvalidOperationException("Сначала отключи Zapret.");
            if (mode=="Vpn") { await startVpn(); return null; }
            if (mode=="Zapret") { if (!zapretRunning) await startZapret(); return null; }
            Exception vpnError=null;
            try { await startVpn(); }
            catch (Exception error) { token.ThrowIfCancellationRequested(); vpnError=error; }
            try {
                token.ThrowIfCancellationRequested();
                if (!zapretRunning) await startZapret();
            } catch (Exception error) {
                if (token.IsCancellationRequested) {
                    if (vpnError==null) stopVpn();
                    token.ThrowIfCancellationRequested();
                }
                if (vpnError!=null) throw new InvalidOperationException("Не удалось подключиться.\nVPN: "+vpnError.Message+"\nZapret: "+error.Message);
                return "Zapret не запустился. "+error.Message;
            }
            return vpnError==null ? null : "VPN не запустился. "+vpnError.Message;
        }
    }

    public sealed partial class Shell
    {
        Button homeSelector;
        bool combinedSession;
        string partialTitle,partialDetail;
        void ClearCombinedSession()
        {
            combinedSession=false; partialTitle=null; partialDetail=null;
        }
        void CheckCombinedSession(bool zapretUp,bool vpnUp)
        {
            if (!combinedSession || connectionChanging || busy || SweepLocked || sessionEnding) return;
            if (!zapretUp && !vpnUp) {
                ClearCombinedSession();
                return;
            }
            if (zapretUp && vpnUp) { partialTitle=null; partialDetail=null; return; }
            string title=vpnUp ? "Работает только VPN" : "Работает только Zapret";
            if (partialTitle==title) return;
            string reason=(partialTitle==null ? partialDetail : null) ?? (vpnUp ? "Zapret остановился." : "VPN отключился.");
            partialTitle=title;
            partialDetail=reason+(vpnUp ? "" : vpn.Locked ? " Kill Switch блокирует сеть." : " Трафик может идти напрямую.");
            AddLog(title+". "+partialDetail);
            if (tray!=null) tray.ShowBalloonTip(7000,title,partialDetail,System.Windows.Forms.ToolTipIcon.Warning);
        }
        void ShowConnectionState(bool zapretUp,bool vpnUp,bool external)
        {
            CheckCombinedSession(zapretUp,vpnUp);
            if (liveState==null) return;
            liveState.Text=partialTitle ?? (vpnUp ? (zapretUp ? "Zapret и VPN включены" : "Включён только VPN") :
                zapretUp ? "Zapret работает" : external ? "Zapret запущен другой программой" : "Готов к запуску");
            if (vpn.Locked && !vpnUp) liveState.Text="Kill Switch · сеть заблокирована";
            liveState.Foreground=partialTitle!=null || vpn.Locked && !vpnUp ? Color("#FFCD87") : Muted;
            liveState.ToolTip=partialDetail;
        }
        internal void PreviewPartialConnection()
        {
            if (!preview) throw new InvalidOperationException();
            combinedSession=true;
            ShowConnectionState(false,true,false);
            if (liveState.Text!="Работает только VPN") throw new InvalidOperationException("Нет предупреждения о сбое Zapret.");
            ShowConnectionState(true,true,false);
            if (partialTitle!=null) throw new InvalidOperationException("Предупреждение осталось после восстановления.");
            PreviewActiveButton();
            ShowConnectionState(true,false,false);
            if (liveState.Text!="Работает только Zapret" || !partialDetail.Contains("напрямую"))
                throw new InvalidOperationException("Нет предупреждения о сбое VPN.");
            ClearCombinedSession();
        }
        internal void PreviewSelectorHover()
        {
            if (!preview) throw new InvalidOperationException();
            var state=(Border)homeSelector.Template.FindName("State",homeSelector);
            state.Opacity=0.08;
            if (((StackPanel)homeSelector.Content).Children.Count!=2 || homeSelector.ActualWidth<280)
                throw new InvalidOperationException("Проверь область выбора стратегии и сервера.");
        }

        public void ApplyStartup()
        {
            if (preview || setupVisible || startInTray) return;
            startInTray=true;
            Window.Loaded+=ConnectAtLogin;
            Window.WindowState=WindowState.Minimized;
        }
        async void ConnectAtLogin(object sender,RoutedEventArgs e)
        {
            Window.Loaded-=ConnectAtLogin;
            if (busy || setupVisible || vpn.Engaged || engine.Running || windowClosed) return;
            await Guard(async token=>{
                try { await ChangeConnection(token,true); }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) { StartupMessage("Не удалось подключиться при входе. "+error.Message); }
            },true);
        }
        void StartupMessage(string text)
        {
            RecordStartupNotice(text);
            if (tray!=null) tray.ShowBalloonTip(6000,"Zapret",text,System.Windows.Forms.ToolTipIcon.Warning);
        }

        Border StartupCard()
        {
            string exe=ApplicationPaths.SourceExecutable;
            bool scheduled=!preview && AutoStart.Enabled(exe);
            string readError=preview ? null : AutoStart.ReadError;
            bool legacy=!preview && AutoStart.BypassEnabled(Root);
            var toggle=new CheckBox { IsChecked=scheduled || legacy,IsEnabled=readError==null && !busy };
            string mode=WantVpn ? (WantZapret ? "Вместе" : "VPN") : "Zapret";
            var row=(FrameworkElement)ToggleRow("Подключаться с Windows",
                "Программа откроется в трее и включит последний режим. Сейчас выбран «"+mode+"».",toggle);
            var body=Stack(row);
            if (legacy) body.Children.Add(Text("Включён старый запуск службы. Выключи и снова включи переключатель, чтобы использовать режим с главной.",14,Muted));
            if (readError!=null) {
                body.Children.Add(Text("Не удалось проверить автозапуск. "+readError,14,Muted));
                body.Children.Add(Wide("Проверить снова",()=>{ if (setupVisible) RenderSetup(); else Navigate("Settings"); }));
            }
            if (!String.IsNullOrWhiteSpace(startupHint)) body.Children.Add(Text(startupHint,14,Muted));
            toggle.Click+=async (sender,e)=>{
                if (preview || busy) { toggle.IsChecked=scheduled || legacy; return; }
                bool enabled=toggle.IsChecked==true;
                toggle.IsEnabled=false;
                await Guard(async token=>{
                    if (enabled) {
                        NeedBundle();
                        if (!WantZapret && vpnProfiles.Current==null) throw new InvalidOperationException("Сначала выбери VPN-сервер или режим «Zapret» на главной.");
                        if (!WantZapret && !vpnProfiles.AllTraffic && !HasVpnRoutes()) throw new InvalidOperationException("Сначала выбери сайты для VPN в «Маршрутах» или включи VPN для всего трафика.");
                        if (!WantVpn && selected==null) throw new InvalidOperationException("Сначала выбери стратегию.");
                        settings.ConnectionMode=ChosenMode;
                        if (WantZapret && selected!=null) settings.Strategy=selected.Name;
                        Save();
                    }
                    // Retire only the previous automatic service for this bundle. Leave the current session alone.
                    if (!enabled && AutoStart.BypassEnabled(Root))
                        await Engine.RunTool("sc.exe",new[]{"config","zapret","start=","demand"},token);
                    AutoStart.Set(exe,enabled);
                    startupHint=null;
                    AddLog(enabled ? "Автоподключение включено." : "Автоподключение выключено.");
                },true);
                if (setupVisible) RenderSetup();
                else if (currentPage=="Settings") Navigate("Settings");
            };
            return Card(body);
        }
    }
}
