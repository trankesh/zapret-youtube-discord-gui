using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZapretDesktop
{
    public sealed partial class Shell
    {
        enum SettingsTab { App, Zapret, Vpn }
        SettingsTab settingsTab;
        ScrollViewer settingsScroll;
        VpnProfiles vpnProfiles=new VpnProfiles();
        VpnCore vpn;
        string vpnError, vpnNotice;
        TextBlock vpnHome, vpnState;
        Image titleFlag,statusFlag;
        static DockPanel FlagLine(TextBlock caption,out Image flag)
        {
            var line=new DockPanel { HorizontalAlignment=HorizontalAlignment.Center,Margin=caption.Margin };
            caption.Margin=new Thickness(0);
            flag=new Image { Width=24,Height=17,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed };
            line.Children.Add(flag); line.Children.Add(caption);
            return line;
        }
        Button vpnAction, vpnTabButton;
        ComboBox vpnMode;
        bool vpnPicker;

        void LoadVpn()
        {
            vpn=new VpnCore(data);
            if (preview) return;
            try { vpnProfiles=VpnProfiles.Load(data); }
            catch (InvalidDataException ex) { vpnError=ex.Message; }
        }
        void UpdateVpn(Action<VpnProfiles> change)
        {
            if (vpnError!=null) throw new InvalidOperationException(vpnError);
            if (vpn.Engaged) throw new InvalidOperationException("Сначала отключи VPN, чтобы изменить подключение.");
            var next=new VpnProfiles { KillSwitch=vpnProfiles.KillSwitch,Selected=vpnProfiles.Selected,AllTraffic=vpnProfiles.AllTraffic,Sources=vpnProfiles.Sources.ToList() };
            change(next);
            if (!preview) next.Save(data);
            vpnProfiles=next;
            RefreshVpn();
        }
        void RefreshVpn()
        {
            if (vpn.UnexpectedExit && !busy && !connectionChanging) {
                vpn.StopChildren();
                vpnNotice=vpn.Locked ? "Туннель остановился. Kill Switch блокирует сеть. Нажми «Отключить», чтобы снять блокировку." : "Туннель остановился. Трафик больше не идёт через VPN.";
                AddLog(vpnNotice);
                if (!combinedSession || !engine.Running && Engine.ServiceState()!="Running") {
                    if (tray!=null) tray.ShowBalloonTip(5000,"VPN отключён",vpnNotice,System.Windows.Forms.ToolTipIcon.Warning);
                    if (Window.IsVisible && !SweepLocked) MessageBox.Show(Window,vpnNotice,"VPN",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            }
            var node=vpnProfiles.Current;
            string display=node==null ? null : ServerName(node);
            string label=vpn.Running ? "VPN включён · "+(display ?? vpn.ActiveName) : vpn.Locked ? "Kill Switch · сеть заблокирована" : node==null ? "VPN · не выбран" : "VPN выключен · "+display;
            if (vpnHome!=null) {
                var flag=node==null ? null : ServerFlag(node.CountryCode ?? node.Name);
                titleFlag.Source=WantZapret ? null : flag;
                statusFlag.Source=WantZapret && (!vpn.Locked || vpn.Running) ? flag : null;
                titleFlag.Visibility=titleFlag.Source==null ? Visibility.Collapsed : Visibility.Visible;
                statusFlag.Visibility=statusFlag.Source==null ? Visibility.Collapsed : Visibility.Visible;
                pickerTitle.Text=WantZapret ? (selected==null ? "Выбрать стратегию" : selected.Name) :
                    (node==null ? "Выбрать сервер" : display);
                vpnHome.Text=WantZapret || vpn.Locked && !vpn.Running ? label :
                    node==null ? "Сервер VPN не выбран" : node.Protocol+" · "+(vpn.Running ? "VPN включён" : "VPN выключен");
                vpnHome.ToolTip=label;
                vpnHome.Foreground=vpn.Running ? Accent : Muted;
            }
            if (vpnState!=null) vpnState.Text=label;
            if (vpnMode!=null) vpnMode.IsEnabled=!busy && !vpn.Engaged;
            if (modeButtons!=null) modeButtons.IsEnabled=!busy && !vpn.Engaged && !engine.Running;
            if (killToggle!=null) killToggle.IsEnabled=!busy && !vpn.Engaged;
            if (vpnAction!=null) {
                vpnAction.IsEnabled=!busy && (vpn.Engaged || Ready && node!=null);
                vpnAction.Content=vpn.Engaged ? "Отключить VPN" : vpn.Locked ? "Снять блокировку" : "Включить VPN";
            }
        }
        bool HasVpnRoutes()
        {
            var routes=new DomainRoutes(Root);
            return routes.Configured.Any(d=>routes.Mode(d)==RouteMode.Vpn);
        }
        async Task StartVpn(CancellationToken token)
        {
            NeedBundle();
            var node=vpnProfiles.Current;
            if (node==null) throw new InvalidOperationException("Выбери сервер на главной вкладке VPN.");
            var routes=new DomainRoutes(Root);
            if (!vpnProfiles.AllTraffic && !routes.Configured.Any(d=>routes.Mode(d)==RouteMode.Vpn))
                throw new InvalidOperationException("Выбери сервис или домен в «Маршрутах» и задай «Через VPN». Для всего трафика смени режим в настройках VPN.");
            await vpn.Start(node,routes,vpnProfiles.AllTraffic,vpnProfiles.KillSwitch,token);
            vpnNotice=null;
            AddLog("Туннель VPN запущен.");
        }
        void ShowSettings(SettingsTab tab) { settingsTab=tab; Navigate("Settings"); }
        UIElement SettingsPage()
        {
            var host=new DockPanel();
            var tabs=ButtonGrid(3,Button("Приложение",()=>ShowSettings(SettingsTab.App),settingsTab==SettingsTab.App,false),
                Button("Zapret",()=>ShowSettings(SettingsTab.Zapret),settingsTab==SettingsTab.Zapret,false),
                Button("VPN",()=>ShowSettings(SettingsTab.Vpn),settingsTab==SettingsTab.Vpn,false));
            tabs.Margin=new Thickness(0,0,0,12); DockPanel.SetDock(tabs,Dock.Top); host.Children.Add(tabs);
            settingsScroll=(ScrollViewer)Scroll(settingsTab==SettingsTab.Vpn ? VpnSettings() : settingsTab==SettingsTab.App ? AppSettings() : ZapretSettings());
            host.Children.Add(settingsScroll);
            return host;
        }

        UIElement VpnSettings()
        {
            if (vpnError!=null) return Card(Text(vpnError,15,Muted));
            var content=new StackPanel();
            if (!String.IsNullOrEmpty(vpnNotice)) { content.Children.Add(Text(vpnNotice,14,Accent)); Gap(content,10); }
            var sources=Stack(Label("ПОДПИСКИ И СЕРВЕРЫ"));
            if (vpnProfiles.Sources.Count==0) {
                sources.Children.Add(Text("Добавь HTTPS-ссылку от провайдера или ключ сервера.",15,Muted)); Gap(sources,12);
            }
            sources.Children.Add(Wide("Добавить подписку или ключ",AddSubscription,vpnProfiles.Sources.Count==0));
            foreach (var source in vpnProfiles.Sources) {
                var item=source;
                Gap(sources,10);
                sources.Children.Add(Text(item.Name,17,null));
                sources.Children.Add(Text("Серверов: "+item.Nodes.Count+" · "+item.Updated,14,Muted));
                if (!String.IsNullOrEmpty(item.Usage)) sources.Children.Add(Text(item.Usage,14,Accent));
                if (item.RefreshHours>0) sources.Children.Add(Text("Интервал обновления от провайдера · "+item.RefreshHours+" ч",14,Muted));
                if (!String.IsNullOrEmpty(item.Announcement)) sources.Children.Add(Text("Сообщение провайдера · "+item.Announcement,14,Muted));
                if (item.Skipped>0) sources.Children.Add(Text("Пропущено записей: "+item.Skipped,14,Muted));
                Gap(sources,10);
                var remove=Button("Удалить",()=>{
                    if (MessageBox.Show(Window,"Убрать «"+item.Name+"» и её серверы?","Подписки",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                    UpdateVpn(p=>p.Replace(item,null)); vpnNotice=null; Navigate("Settings");
                });
                if (item.Url==null) sources.Children.Add(remove);
                else {
                    var refresh=Button("Обновить",()=>{});
                    refresh.Click+=async (sender,e)=>{
                        refresh.Content="Загрузка…";
                        await Guard(t=>ImportSubscription(item.Url,item.Name,item,t),false);
                        refresh.Content="Обновить";
                    };
                    sources.Children.Add(ButtonGrid(2,refresh,remove));
                }
            }
            content.Children.Add(Card(sources)); Gap(content,14);
            vpnState=Text("",16,null);
            var mode=vpnMode=new ComboBox { ItemsSource=new[]{"Только выбранные домены","Весь трафик, кроме исключений"},SelectedIndex=vpnProfiles.AllTraffic ? 1 : 0,
                Margin=new Thickness(0,10,0,10),IsEnabled=!vpn.Running };
            var hint=Text("",14,Muted);
            Action describe=()=>hint.Text=vpnProfiles.AllTraffic ? "Правила «Через Zapret» и «Напрямую» идут вне VPN. Локальная сеть остаётся доступной." :
                "В «Маршрутах» выбери «Через VPN» для сервиса или отдельного домена. Остальные подключения идут без VPN.";
            describe();
            mode.SelectionChanged+=(sender,e)=>{
                if ((mode.SelectedIndex==1)==vpnProfiles.AllTraffic) return;
                if (busy) { mode.SelectedIndex=vpnProfiles.AllTraffic ? 1 : 0; return; }
                try { UpdateVpn(p=>p.AllTraffic=mode.SelectedIndex==1); describe(); }
                catch (Exception ex) { mode.SelectedIndex=vpnProfiles.AllTraffic ? 1 : 0; MessageBox.Show(Window,ex.Message,"VPN"); }
            };
            vpnAction=Wide("Включить VPN",()=>{
                var ignored=Guard(async token=>{
                    if (vpn.Engaged) { ClearCombinedSession(); vpn.Stop(); }
                    else await StartVpn(token);
                    if (currentPage=="Settings" && settingsTab==SettingsTab.Vpn) Navigate("Settings");
                },true);
            });
            var connectPanel=Stack(Label("ПОДКЛЮЧЕНИЕ"),vpnState,mode,hint,new Border {Height=12},
                Wide("Выбрать сервер",()=>{ Navigate("Home"); OpenStrategySheet(); OpenVpnPicker(); }),vpnAction,
                Text("При работе туннеля используется DNS Cloudflare по HTTPS. Режим запуска выбирается на главной.",14,Muted));
            content.Children.Add(Card(connectPanel));
            Gap(content,14);
            var kill=killToggle=new CheckBox { IsChecked=vpnProfiles.KillSwitch };
            kill.Click+=(s,e)=>{
                try { UpdateVpn(p=>p.KillSwitch=kill.IsChecked==true); }
                catch (Exception ex) { kill.IsChecked=vpnProfiles.KillSwitch; MessageBox.Show(Window,ex.Message,"VPN"); }
            };
            content.Children.Add(Card(Stack(Label("ЗАЩИТА СОЕДИНЕНИЯ"),
                ToggleRow("Kill Switch","При сбое туннеля блокирует сеть на ПК до нажатия «Отключить» или выхода из приложения. Во время работы учитывает прямые маршруты. Может ограничить доступ к локальной сети.",kill),
                new Border {Height=12},Text("Встроены sing-box "+VpnCore.Version+" и Xray 26.11.9",14,Muted))));
            return content;
        }

        void AddSubscription()
        {
            if (vpn.Running) throw new InvalidOperationException("Сначала отключи VPN.");
            var name=new TextBox { Tag="Название (необязательно)",MaxLength=80,Margin=new Thickness(0,0,0,12) };
            var secret=new PasswordBox { Background=Color("#1C2220"),Foreground=Brushes.White,BorderBrush=Color("#48534E"),Padding=new Thickness(10),MaxLength=2097152 };
            var info=Text("Вставь HTTPS-ссылку, ключ, список ссылок, Base64, Clash YAML или JSON sing-box / Xray. Поддерживаются VLESS и XHTTP, VMess, Trojan, Shadowsocks, Hysteria 2, TUIC, AnyTLS, HTTP и SOCKS5.",15,Muted);
            var panel=Stack(info,new Border {Height=18},name,Label("ССЫЛКА ИЛИ КЛЮЧ"),secret,new Border {Height=10},
                Button("Вставить из буфера",()=>{ secret.Password=Clipboard.GetText().Trim(); },false,false),
                Text("Используй только доверенные подписки. Ссылка и ключи будут зашифрованы для твоей учётной записи Windows.",14,Muted));
            var confirm=Button("Добавить",()=>{},true,false);
            var dialog=Surface("Добавить VPN",panel,confirm);
            confirm.IsEnabled=false; secret.PasswordChanged+=(s,e)=>{ using (var value=secret.SecurePassword) confirm.IsEnabled=value.Length>0; };
            confirm.Click+=(s,e)=>dialog.DialogResult=true;
            if (dialog.ShowDialog()!=true) return;
            string input=secret.Password; secret.Clear();
            vpnNotice="Загружаем серверы…";
            if (!setupVisible) Navigate("Settings");
            var ignored=Guard(async token=>{
                try { await ImportSubscription(input,name.Text,null,token); }
                catch {
                    vpnNotice="Список серверов не изменился.";
                    if (currentPage=="Settings" && settingsTab==SettingsTab.Vpn) Navigate("Settings");
                    throw;
                }
            },false);
        }

        async Task ImportSubscription(string input,string name,VpnSubscription previous,CancellationToken token)
        {
            if (vpn.Running) throw new InvalidOperationException("Сначала отключи VPN.");
            var next=await VpnImport.Read(input,name,token);
            previous=previous ?? vpnProfiles.Sources.FirstOrDefault(s=>s.Url!=null && s.Url==next.Url);
            if (previous==null && vpnProfiles.Sources.Any(s=>s.Nodes.Any(n=>next.Nodes.Any(x=>x.Key==n.Key))))
                throw new InvalidDataException("Сервер с таким именем уже добавлен. Укажи другое название для списка.");
            bool lost=vpnProfiles.Current!=null && previous!=null && previous.Nodes.Contains(vpnProfiles.Current) && !next.Nodes.Any(n=>n.Key==vpnProfiles.Selected);
            if (setupVisible && settings.ConnectionMode==null) { settings.ConnectionMode=ChosenMode; Save(); }
            UpdateVpn(p=>{
                p.Replace(previous,next);
                if (previous==null && p.Sources.Count==1) p.Selected=next.Nodes[0].Key;
            });
            latencies.Clear();
            if (!setupVisible && previous==null && vpnProfiles.Sources.Count==1 && settings.ConnectionMode==null) { settings.ConnectionMode="Both"; Save(); }
            vpnNotice=lost ? "Сервер исчез из подписки. Выбери другой на главной." : "Загружено серверов: "+next.Nodes.Count+".";
            if (setupVisible) RenderSetup();
            else if (currentPage=="Settings" && settingsTab==SettingsTab.Vpn) Navigate("Settings");
            else if (currentPage=="Home") Navigate("Home");
        }

        void OpenVpnPicker()
        {
            if (vpnTabButton!=null) vpnTabButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }

        public void PreviewVpn(bool picker)
        {
            if (!preview) throw new InvalidOperationException();
            if (!picker) { settingsTab=SettingsTab.Vpn; Navigate("Settings"); return; }
            var demo=VpnImport.Parse("trojan://demo@fi.example:443#FI\nhy2://demo@de.example:443#Германия","Пример подписки",null);
            vpnProfiles.Sources.Add(demo); vpnProfiles.Selected=demo.Nodes[0].Key;
            latencies[demo.Nodes[0].Key]=39; latencies[demo.Nodes[1].Key]=62;
            settingsTab=SettingsTab.App;
            Navigate("Home"); Window.UpdateLayout(); OpenStrategySheet(); OpenVpnPicker();
        }
    }
}
