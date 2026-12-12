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
        bool setupVisible;
        int setupStep = 1;
        HostsPlan hostsPlan;
        string hostsRemote, ipsetRemote;
        string hostsNote = "Ещё не проверяли", ipsetNote = "Ещё не проверяли";
        bool ipsetCurrent;
        string BackupDirectory { get { return Path.Combine(data, "backups"); } }
        const string IpsetUrl = "https://raw.githubusercontent.com/Flowseal/zapret-discord-youtube/refs/heads/main/.service/ipset-service.txt";
        bool preparingBundle;
        string setupMode,setupServer;
        bool? setupAllTraffic;
        void ClearSetupChoice() { setupMode=null; setupServer=null; setupAllTraffic=null; }
        void StartSetup() { StopSetupCheck(); ClearSetupChoice(); setupVisible = true; setupStep = 1; RenderSetup(); }
        public void PreviewSetup(int step)
        {
            if (!preview) throw new InvalidOperationException();
            setupVisible=true; setupStep=step;
            string root=settings.Root;
            try {
                if (step==1) settings.Root="";
                checkingLists=step==2;
                RenderSetup();
            } finally { settings.Root=root; checkingLists=false; }
        }
        Button Wide(string label, Action action, bool primary = false)
        {
            return Button(label,action,primary);
        }
        CancellationTokenSource setupCheck;
        bool checkingLists;
        void StopSetupCheck() { if (setupCheck!=null) setupCheck.Cancel(); }
        void SetupStep(int step)
        {
            StopSetupCheck(); setupStep=step; RenderSetup();
            if (step==2 && !preview) { var ignored=CheckSetupLists(); }
        }
        async Task CheckSetupLists()
        {
            var check=new CancellationTokenSource(); setupCheck=check;
            try { await CheckPrerequisites(check.Token); }
            catch (OperationCanceledException) { }
            catch (Exception error) { AddLog("Проверка списков: "+error.Message); }
            finally { if (setupCheck==check) { setupCheck=null; RefreshUpdates(); } check.Dispose(); }
        }
        void RenderSetup()
        {
            actions.Clear(); leaveEditor=null; gameToggle=null; gameCaption=null; testResults=null; testProgress=null; serviceState=null; logItems=null; connect=null; installedVersionText=null;
            currentTestButton=null; cancelTest=null; testMeter=null;
            strategyOverlay=null; homeRoot=null; currentPage="Setup";
            ((RowDefinition)Window.FindName("HeaderRow")).Height=new GridLength(58);
            ((RowDefinition)Window.FindName("FooterRow")).Height=new GridLength(0);
            ((RowDefinition)Window.FindName("NavigationRow")).Height=new GridLength(0);
            Find<Grid>("HeaderBar").Visibility=Visibility.Visible; Find<StackPanel>("PageHeader").Visibility=Visibility.Visible;
            Find<Border>("BottomNavigation").Visibility=Visibility.Collapsed; Find<TextBlock>("StatusLine").Visibility=Visibility.Collapsed;
            Find<Grid>("PageLayout").Margin=new Thickness(20,6,20,16);
            string[] headings={"Быстрый старт","Адреса сайтов","Режим подключения","Всё готово"};
            Find<TextBlock>("PageTitle").Text=headings[setupStep-1];
            Find<TextBlock>("PageSubtitle").Visibility=Visibility.Visible;
            Find<TextBlock>("PageSubtitle").Text="Шаг "+setupStep+" из 4  ·  Можно пропустить";
            var content=new StackPanel(); var navigation=new StackPanel();
            var progress=new Grid { Margin=new Thickness(0,0,0,20) };
            for (int i=0;i<4;i++) {
                progress.ColumnDefinitions.Add(new ColumnDefinition());
                var bar=new Border { Height=4,CornerRadius=new CornerRadius(2),Background=i<setupStep ? Accent : Color("#34413C"),
                    Margin=new Thickness(i==0 ? 0 : 3,0,i==3 ? 0 : 3,0) };
                Grid.SetColumn(bar,i); progress.Children.Add(bar);
            }
            content.Children.Add(progress);
            if (setupStep==1) {
                bool ready=Bundle.UsableForSetup(Root);
                bool missing=!ready && !String.IsNullOrWhiteSpace(Root);
                var intro=Stack(HelpHeader(ready ? "ТЕКУЩИЙ НАБОР" : "РЕКОМЕНДУЕМ",BundleGuide),
                    Text((ready ? "Flowseal " : "Встроенный Flowseal ")+(ready ? Bundle.Version(Root) : EmbeddedBundle.Version),19,null));
                Gap(intro,8);
                intro.Children.Add(Text(ready ? "Оставь выбранный набор. Все твои правила и настройки сохранятся." :
                    missing ? "Прежняя папка недоступна. Можно продолжить со встроенным набором или выбрать новую папку." :
                    "Всё нужное для Zapret уже есть в приложении. Скачивать файлы отдельно не нужно.",15,Muted));
                if (ready) {
                    var path=Text(preview ? @"C:\Zapret\Flowseal" : Root,13,Muted);
                    path.TextWrapping=TextWrapping.NoWrap; path.TextTrimming=TextTrimming.CharacterEllipsis; path.ToolTip=Root;
                    Gap(intro,8); intro.Children.Add(path);
                }
                content.Children.Add(Card(intro)); Gap(content,14);
                if (missing && !preview && (vpn.Running || engine.Running || Engine.ServiceState()=="Running" && Engine.ServiceMatches(Root)))
                    content.Children.Add(Wide("Отключить прежнее подключение",()=>{ var ignored=Guard(async token=>{ vpn.Stop(); if(engine.Running) engine.Stop(); if(Engine.ServiceState()=="Running" && Engine.ServiceMatches(Root)) await Engine.ServiceAction(Root,"stop",token); RenderSetup(); },true); }));
                var options=Stack(Wide("Выбрать папку…",SelectSetupFolder));
                if (ready) options.Children.Add(Wide("Использовать встроенный набор",()=>PrepareBundle(true,RenderSetup)));
                options.Children.Add(Wide("Релизы Flowseal ↗",OpenFlowsealReleases));
                options.Margin=new Thickness(0,12,0,0);
                content.Children.Add(new Expander {Header=Text("Другой набор Flowseal",16,null),Foreground=Muted,Content=options});
                Gap(content,18);
                content.Children.Add(Text("Можно сразу перейти на главную. Обновить списки и добавить VPN получится и позже.",14,Muted));
                if (preparingBundle) content.Children.Add(new WaveIndicator {IsIndeterminate=true,Margin=new Thickness(0,16,0,0)});
                navigation.Children.Add(Wide(preparingBundle ? "Подготовка набора…" : "Настроить по шагам",()=>PrepareBundle(false,()=>SetupStep(2)),true));
                navigation.Children.Add(Wide("Пропустить всё и открыть главную",()=>PrepareBundle(false,()=>FinishSetup(false))));
            } else if (setupStep==2) {
                bool updates=hostsPlan!=null && !hostsPlan.Current || ipsetRemote!=null && !ipsetCurrent;
                bool failed=hostsPlan==null || ipsetRemote==null;
                var lists=Stack(HelpHeader("HOSTS И IPSET",HostsGuide),
                    Text(checkingLists ? "Проверяем списки…" : failed ? "Проверка не завершена" : updates ? "Есть обновления" : "Списки актуальны",18,null));
                Gap(lists,8);
                lists.Children.Add(Text(checkingLists ? "Ждать необязательно. Проверку можно повторить в настройках." :
                    failed ? "Продолжай с текущими списками или повтори проверку позже." :
                    updates ? "Рекомендуем обновить адреса, если сайты не открываются. Перед записью покажем изменения." :
                    "Обновление не требуется.",14,Muted));
                if (checkingLists) lists.Children.Add(new WaveIndicator {IsIndeterminate=true,Margin=new Thickness(0,14,0,0)});
                else if (failed || updates) {
                    Gap(lists,12);
                    lists.Children.Add(failed ? Wide("Проверить ещё раз",()=>SetupStep(2)) :
                        Wide("Обновить списки",()=>{ var ignored=Guard(UpdateLists,true); },true));
                }
                content.Children.Add(Card(lists)); Gap(content,12);
                var dns=Stack(HelpHeader("ЗАЩИЩЁННЫЙ DNS",DnsGuide),Text("Если сайты открываются нормально, оставь текущий DNS.",14,Muted));
                Gap(dns,12); dns.Children.Add(Wide("Настроить DNS",OpenDns));
                content.Children.Add(Card(dns));
                navigation.Children.Add(ButtonGrid(2,Button("Назад",()=>SetupStep(1)),Button(checkingLists || failed || updates ? "Пропустить" : "Далее",()=>SetupStep(3),checkingLists || failed || !updates)));
            } else if (setupStep==3) {
                SetupConnection(content,navigation);
            } else {
                string mode=WantVpn ? (WantZapret ? "Zapret и VPN" : "VPN") : "Zapret";
                bool needsSites=WantVpn && !vpnProfiles.AllTraffic && !HasVpnRoutes();
                content.Children.Add(Text(mode,21,null)); Gap(content,8);
                content.Children.Add(Text(needsSites ? "Чтобы подключить VPN, выбери сайты в «Маршрутах» и задай для них «Через VPN»." :
                    WantZapret ? "Сначала попробуй текущую стратегию. Если сайты не откроются, запусти автоподбор во вкладке «Проверка»." :
                    "Нажми «Подключить» на главной. Там же можно сменить сервер.",15,Muted));
                Gap(content,18); content.Children.Add(StartupCard());
                Gap(content,14); content.Children.Add(Text("Вернуться к мастеру можно в «Настройки → Zapret».",14,Muted));
                if (needsSites) navigation.Children.Add(Wide("Выбрать сайты",()=>FinishSetup(false,true),true));
                else if (WantZapret) navigation.Children.Add(Wide("Перейти к автоподбору",()=>FinishSetup(true)));
                navigation.Children.Add(ButtonGrid(2,Button("Назад",()=>SetupStep(3)),Button("На главную",()=>FinishSetup(false),!needsSites)));
            }
            var layout=new Grid(); layout.RowDefinitions.Add(new RowDefinition()); layout.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            layout.Children.Add(Scroll(content)); navigation.Margin=new Thickness(0,16,0,0); Grid.SetRow(navigation,1); layout.Children.Add(navigation);
            Find<ContentControl>("Page").Content=layout;
            if(busy) foreach(var button in actions) button.IsEnabled=false;
        }
        void PrepareBundle(bool replace,Action next)
        {
            if (busy) return;
            if (!replace && Bundle.UsableForSetup(Root)) { next(); return; }
            var ignored=Guard(async token=>{
                preparingBundle=true;
                try {
                    RenderSetup();
                    string root=preview ? EmbeddedBundle.Extract(data,settings.BundleProfile) : await Task.Run(()=>EmbeddedBundle.Extract(data,settings.BundleProfile),token);
                    token.ThrowIfCancellationRequested();
                    SetBundleRoot(root);
                } finally {
                    preparingBundle=false;
                    if (setupVisible) RenderSetup();
                }
                next();
            },!preview);
        }

        void SetupConnection(StackPanel content,StackPanel navigation)
        {
            var modes=new[]{"Zapret","Vpn","Both"};
            var choice=new ComboBox {ItemsSource=new[]{"Только Zapret","Только VPN","Zapret и VPN"},SelectedIndex=Math.Max(0,Array.IndexOf(modes,setupMode ?? ChosenMode))};
            var hint=Text("",15,Muted);
            var card=Stack(Label("КАК ПОДКЛЮЧАТЬСЯ"),choice,new Border{Height=12},hint);
            var extra=new StackPanel();
            content.Children.Add(Card(card)); Gap(content,12); content.Children.Add(extra);
            var skip=Button("Пропустить",()=>{ ClearSetupChoice(); SetupStep(4); });
            var next=Wide("Продолжить",()=>{
                string previous=settings.ConnectionMode;
                if (choice.SelectedIndex!=0 && (setupServer!=vpnProfiles.Selected || setupAllTraffic!=vpnProfiles.AllTraffic))
                    UpdateVpn(p=>{ p.Selected=setupServer; p.AllTraffic=setupAllTraffic.Value; });
                settings.ConnectionMode=modes[choice.SelectedIndex];
                try { Save(); } catch { settings.ConnectionMode=previous; throw; }
                SetupStep(4);
            },true);
            Action describe=()=>{
                extra.Children.Clear();
                bool useVpn=choice.SelectedIndex!=0;
                hint.Text=useVpn ? (choice.SelectedIndex==1 ? "Подключение через твой VPN-сервер. Zapret останется выключенным." :
                    "Zapret и VPN будут включаться одной кнопкой.") :
                    "Рекомендуем для начала. Подписка на VPN не нужна.";
                var nodes=vpnProfiles.Sources.SelectMany(s=>s.Nodes).ToArray();
                var node=nodes.FirstOrDefault(n=>n.Key==setupServer) ?? vpnProfiles.Current ?? nodes.FirstOrDefault();
                if (useVpn) {
                    var panel=Stack(Label("СЕРВЕР VPN"));
                    if (node==null) {
                        panel.Children.Add(Text("Нужна ссылка на подписку или ключ от VPN. Если их нет, выбери «Только Zapret».",14,Muted));
                        Gap(panel,12); panel.Children.Add(Wide("Добавить VPN",AddSubscription,true));
                    } else {
                        setupServer=node.Key;
                        if (!setupAllTraffic.HasValue) setupAllTraffic=vpnProfiles.AllTraffic;
                        var servers=new ComboBox {ItemsSource=nodes.Select(ServerName).ToArray(),SelectedIndex=Array.IndexOf(nodes,node)};
                        servers.SelectionChanged+=(sender,e)=>{
                            if (servers.SelectedIndex>=0) setupServer=nodes[servers.SelectedIndex].Key;
                        };
                        panel.Children.Add(servers); Gap(panel,10);
                        var scope=new ComboBox {ItemsSource=new[]{"Только выбранные сайты","Весь трафик, кроме исключений"},SelectedIndex=setupAllTraffic.Value ? 1 : 0};
                        scope.SelectionChanged+=(sender,e)=>setupAllTraffic=scope.SelectedIndex==1;
                        panel.Children.Add(scope);
                    }
                    extra.Children.Add(Card(panel));
                } else extra.Children.Add(Text("Есть подписка на VPN? Выбери «Только VPN» или «Zapret и VPN» в списке выше.",15,Muted));
                next.Visibility=(!useVpn || node!=null) ? Visibility.Visible : Visibility.Collapsed;
            };
            choice.SelectionChanged+=(s,e)=>{ setupMode=modes[choice.SelectedIndex]; describe(); }; describe();
            navigation.Children.Add(next);
            navigation.Children.Add(ButtonGrid(2,Button("Назад",()=>SetupStep(2)),skip));
        }
        void OpenFlowsealReleases() { System.Diagnostics.Process.Start("https://github.com/Flowseal/zapret-discord-youtube/releases/latest"); }
        void FinishSetup(bool tests,bool routes=false)
        {
            StopSetupCheck(); NeedBundle(); Bundle.ValidateForSetup(Root); settings.SetupVersion = 1; Save(); setupVisible = false;
            ClearSetupChoice(); Navigate(routes ? "Routes" : tests ? "Tests" : "Home");
        }
        void SetSetupRoot(string root)
        {
            StopSetupCheck();
            SetBundleRoot(root);
            settings.SetupVersion=0; Save(); RenderSetup();
        }
        void SetBundleRoot(string root)
        {
            Bundle.ValidateForSetup(root);
            bool same=!String.IsNullOrWhiteSpace(Root) && AutoStart.SamePath(Root,root);
            if (!same && (engine.Running || vpn.Running))
                throw new InvalidOperationException("Сначала отключи Zapret Desktop на главном экране, затем выбери набор.");
            if (!same && !String.IsNullOrWhiteSpace(Root) && Engine.ServiceMatches(Root))
                throw new InvalidOperationException("Перед сменой набора удали привязанную к нему службу zapret в продвинутых настройках.");
            settings.Root = root; if (!same) settings.Strategy = null;
            ipsetRemote = null; ipsetCurrent = false; ipsetNote = "Ещё не проверяли"; results.Clear();
            bundleProblem=null; notifiedBundleRoot=null;
            Save(); Reload();
        }
        void ApplyPendingBundleSelection()
        {
            string request=Path.Combine(data,"select-embedded-flowseal-2.0.0");
            if (!File.Exists(request) || EmbeddedBundle.Version!="2.0.0") return;
            try {
                string root=EmbeddedBundle.Extract(data,settings.BundleProfile);
                if (!String.IsNullOrWhiteSpace(Root) && !AutoStart.SamePath(Root,root) && Engine.ServiceMatches(Root))
                    throw new InvalidOperationException("Сначала удали службу, привязанную к прежнему набору, в продвинутых настройках.");
                string profile=Path.Combine(data,"settings.json");
                string backup=profile+".before-flowseal2";
                if (File.Exists(profile) && !File.Exists(backup)) File.Copy(profile,backup);
                settings.Root=root;
                if (!Bundle.Strategies(root).Any(strategy=>strategy.Name==settings.Strategy)) settings.Strategy="general";
                Save();
                File.Delete(request);
            } catch (Exception error) { RecordStartupNotice("Не удалось выбрать встроенный набор. "+error.Message); }
        }
        void SelectSetupFolder()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Выбери папку Flowseal с файлом service.bat и папкой bin", SelectedPath = Ready ? Root : "", ShowNewFolderButton = false })
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) SetSetupRoot(dialog.SelectedPath);
        }
        void BundleGuide()
        {
            var content = Stack(ReportCards("1. Открой официальные релизы Flowseal.\n\n2. Скачай ZIP-архив и полностью распакуй его.\n\n3. Нажми «Выбрать папку» и укажи корень набора с service.bat, bin, lists и utils.\n\nВстроенный набор можно использовать без скачивания. Версия указана на кнопке."));
            content.Children.Add(Wide("Открыть релизы Flowseal ↗", () => System.Diagnostics.Process.Start("https://github.com/Flowseal/zapret-discord-youtube/releases/latest"), true));
            Surface("Подключение набора", content, null).ShowDialog();
        }
        UIElement UpdateCard()
        {
            var content=Stack(HelpHeader("HOSTS И IPSET",HostsGuide),Text("Hosts: "+hostsNote,14,Muted),new Border {Height=8},Text("IPSet: "+ipsetNote,14,Muted)); Gap(content,16);
            if (checkingLists) content.Children.Add(new WaveIndicator { IsIndeterminate=true, Margin=new Thickness(0,0,0,14) });
            var dnsHosts=new CheckBox {IsChecked=settings.IncludeDnsHosts,IsEnabled=!checkingLists};
            dnsHosts.Click+=(s,e)=>{ settings.IncludeDnsHosts=dnsHosts.IsChecked==true; hostsPlan=hostsRemote==null ? null : HostsUpdate.Plan(HostsUpdate.SystemPath,SecureDns.HostsSource(hostsRemote,settings.IncludeDnsHosts)); hostsNote=hostsPlan==null ? "ещё не проверяли" : hostsPlan.Current ? "актуален" : "доступно обновление"; Save(); RefreshUpdates(); };
            content.Children.Add(ToggleRow("Адреса DNS в hosts","Добавляются при обновлении списков.",dnsHosts)); Gap(content,12);
            bool updates=hostsPlan!=null && !hostsPlan.Current || ipsetRemote!=null && !ipsetCurrent;
            var update=Wide("Обновить hosts и IPSet",()=>{ var ignored=Guard(UpdateLists,true); },updates && !checkingLists);
            update.IsEnabled=!checkingLists; content.Children.Add(update);
            var check=Wide(checkingLists ? "Проверяем обновления…" : "Проверить снова",()=>{ var ignored=Guard(CheckPrerequisites,false); }); check.IsEnabled=!checkingLists; content.Children.Add(check);
            var card=Card(content); card.Padding=new Thickness(16); return card;
        }
        int listCheckGeneration;
        async Task CheckPrerequisites(CancellationToken token)
        {
            NeedBundle(); int generation=++listCheckGeneration; checkingLists=true; hostsNote="Проверяем…"; ipsetNote="Проверяем…"; RefreshUpdates();
            try { await Task.WhenAll(CheckHosts(token),CheckIpSet(token)); token.ThrowIfCancellationRequested(); Save(); }
            finally { if(generation==listCheckGeneration) { checkingLists=false; RefreshUpdates(); } }
        }
        async Task CheckHosts(CancellationToken token)
        {
            try {
                string downloaded=await HostsUpdate.Download(HostsUpdate.Url,token); token.ThrowIfCancellationRequested(); hostsRemote=downloaded; hostsPlan = HostsUpdate.Plan(HostsUpdate.SystemPath, SecureDns.HostsSource(hostsRemote,settings.IncludeDnsHosts));
                hostsNote = hostsPlan.Current ? "актуален" : "нужно обновить: +" + hostsPlan.Added + ", заменить " + hostsPlan.Changed + ", удалить " + hostsPlan.Removed;
                if (hostsPlan.Current) settings.HostsCheckedAt = DateTimeOffset.Now.ToString("o");
            }
            catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); hostsPlan = null; hostsNote = "истекло время ожидания; повтори проверку"; }
            catch (Exception e) { hostsPlan = null; hostsNote = "не удалось проверить: " + e.Message; AddLog(hostsNote); }
        }
        string CanonicalIpSet(string text)
        {
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
            if (lines.Count < 10 || lines.Any(l => !ValidCidr(l))) throw new InvalidDataException("Некорректный список IPSet.");
            return String.Join("\n", lines.OrderBy(l => l, StringComparer.Ordinal));
        }
        async Task CheckIpSet(CancellationToken token)
        {
            try {
                string downloaded=await HostsUpdate.Download(IpsetUrl,token); token.ThrowIfCancellationRequested(); ipsetRemote=downloaded; string expected = CanonicalIpSet(ipsetRemote);
                string file = IpSetUpdatePath();
                ipsetCurrent = false;
                if (File.Exists(file)) { try { ipsetCurrent = expected == CanonicalIpSet(File.ReadAllText(file)); } catch (InvalidDataException) { } }
                ipsetNote = ipsetCurrent ? "актуален" : "доступен свежий список";
                if (!ipsetCurrent && IpSetUpdateChangesMode()) ipsetNote += " · обновление включит фильтр по списку";
                if (ipsetCurrent) settings.IpsetCheckedAt = DateTimeOffset.Now.ToString("o");
            }
            catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); ipsetRemote = null; ipsetCurrent = false; ipsetNote = "истекло время ожидания; повтори проверку"; }
            catch (Exception e) { ipsetRemote = null; ipsetCurrent = false; ipsetNote = "не удалось проверить: " + e.Message; AddLog(ipsetNote); }
        }
        async Task InstallIpSet(CancellationToken token)
        {
            NeedBundle(); EnsureStopped(true); await CheckIpSet(token);
            if(ipsetRemote==null) throw new IOException(ipsetNote);
            token.ThrowIfCancellationRequested(); NeedBundle(); EnsureStopped(true);
            if(!ipsetCurrent) {
                if (IpSetUpdateChangesMode() && MessageBox.Show(Window,"Обновление IPSet включит фильтр по новому списку. Продолжить?","Обновление IPSet",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
                Bundle.WriteBackup(IpSetUpdatePath(),ipsetRemote);
            }
            ipsetCurrent=true; ipsetNote="актуален"; settings.IpsetCheckedAt=DateTimeOffset.Now.ToString("o"); Save(); RefreshUpdates();
        }
        async Task UpdateLists(CancellationToken token)
        {
            Engine.RequireAdmin(); NeedBundle(); await CheckPrerequisites(token);
            if(hostsPlan==null || ipsetRemote==null) throw new IOException("Не удалось получить оба списка. Проверь подключение и попробуй снова. Текущие файлы не изменены.");
            bool updateHosts=!hostsPlan.Current, updateIpset=!ipsetCurrent;
            if(!updateHosts && !updateIpset) return;
            if(updateIpset) EnsureStopped(true);
            bool enableIpSet=updateIpset && IpSetUpdateChangesMode();
            if((updateHosts || enableIpSet) && MessageBox.Show(Window,"Обновить списки адресов?\n\nHosts: добавить доменов "+hostsPlan.Added+", изменить "+hostsPlan.Changed+", убрать устаревших "+hostsPlan.Removed+".\nIPSet: "+(enableIpSet ? "обновить и включить фильтр по списку" : updateIpset ? "обновить" : "уже актуален")+".\n\nДругие записи hosts сохранятся. Перед записью будет создана резервная копия.","Обновление hosts и IPSet",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
            token.ThrowIfCancellationRequested(); NeedBundle();
            if(updateIpset) EnsureStopped(true);
            if(updateHosts) {
                var receipt=HostsUpdate.Apply(hostsPlan,BackupDirectory);
                if(receipt!=null) settings.HostsReceipt=receipt;
                hostsPlan=HostsUpdate.Plan(HostsUpdate.SystemPath,SecureDns.HostsSource(hostsRemote,settings.IncludeDnsHosts));
                hostsNote="актуален"; settings.HostsCheckedAt=DateTimeOffset.Now.ToString("o"); Save();
            }
            if(updateIpset) {
                Bundle.WriteBackup(IpSetUpdatePath(),ipsetRemote); ipsetCurrent=true; ipsetNote="актуален"; settings.IpsetCheckedAt=DateTimeOffset.Now.ToString("o"); Save();
            }
            if(updateHosts) try { await Engine.RunTool("ipconfig.exe",new[]{"/flushdns"},CancellationToken.None); } catch(Exception error) { AddLog("Списки сохранены. Перезапусти браузер: "+error.Message); }
            AddLog("Hosts и IPSet обновлены."); RefreshUpdates();
        }
        bool IpSetUpdateChangesMode() { return Bundle.IsV2(Root) && Bundle.IpMode(Root)!="loaded"; }
        string IpSetUpdatePath()
        {
            string path=Path.Combine(Root,"lists","ipset-all.txt");
            return !Bundle.IsV2(Root) && Bundle.IpMode(Root)!="loaded" ? path+".backup" : path;
        }
        void RefreshUpdates() { if (setupVisible) { if(setupStep==2) RenderSetup(); } else if (currentPage == "Settings") Navigate("Settings"); }
        void HostsGuide()
        {
            ShowReport("Hosts и IPSet","Hosts помогает Windows находить адреса нужных сайтов. IPSet — список адресов для обхода.\n\nВ мастере проверка начинается автоматически. В настройках нажми «Проверить снова».\n\nЕсли есть обновления, нажми «Обновить hosts и IPSet». Перед обновлением отключи Zapret. Изменения hosts потребуют подтверждения. Остальные записи сохранятся.\n\nКопия hosts сохраняется в папке данных приложения, в backups. После обновления перезапусти браузер.\n\nАдреса Secure DNS в hosts помогают находить DNS-серверы, но сами не включают шифрование. Защищённый DNS настраивается отдельно.");
        }
    }
}
