using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ZapretDesktop
{
    public sealed partial class Shell
    {
        enum RoutesTab { Services, Personal, Registries }
        bool previewExpandRoutes;
        bool previewRegistries;
        bool previewPersonalRoutes;
        public void PreviewExpandedRoutes()
        {
            if (!preview) throw new InvalidOperationException();
            previewExpandRoutes=true;
            try { Navigate("Routes"); }
            finally { previewExpandRoutes=false; }
        }
        public void PreviewRegistryRoutes()
        {
            if (!preview) throw new InvalidOperationException();
            previewRegistries=true;
            try { Navigate("Routes"); }
            finally { previewRegistries=false; }
        }
        public void PreviewPersonalRoutes()
        {
            if (!preview) throw new InvalidOperationException();
            previewPersonalRoutes=true;
            try { Navigate("Routes"); }
            finally { previewPersonalRoutes=false; }
        }
        static string RouteLabel(RouteMode mode)
        {
            return mode==RouteMode.Vpn ? "Через VPN" : mode==RouteMode.Zapret ? "Через Zapret" : mode==RouteMode.Exclude ? "Напрямую" : "Не определено";
        }
        RoutePlan ReadRoutePlan(string root)
        {
            string args=null;
            bool installed=false;
            try {
                if (WantZapret && !preview && Engine.ServiceMatches(root)) {
                    using (var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret")) {
                        if (key!=null) args=key.GetValue("ImagePath") as string;
                    }
                    installed=args!=null;
                }
                if (WantZapret && !installed && selected!=null) args=Bundle.Arguments(selected,root,GameFilter.Read(root));
                return new RoutePlan(root,args,WantZapret,WantVpn,vpnProfiles.AllTraffic,installed);
            } catch (Exception e) {
                AddLog("Не удалось прочитать списки стратегии: "+e.Message);
                return new RoutePlan(root,null,WantZapret,WantVpn,vpnProfiles.AllTraffic);
            }
        }
        static string RouteSummary(IEnumerable<RouteMode> modes)
        {
            var paths=modes.Distinct().OrderBy(m=>m).ToArray();
            if (paths.Length==1) return RouteLabel(paths[0]);
            if (paths.Contains(RouteMode.Default)) return "Разные пути";
            if (paths.Length==3) return "3 маршрута";
            return String.Join(" + ",paths.Select(m=>m==RouteMode.Vpn ? "VPN" : m==RouteMode.Zapret ? "Zapret" : "Напрямую"));
        }
        string RouteHint(DomainRoutes draft,string domain,bool service)
        {
            var mode=draft.Mode(domain);
            if (mode==RouteMode.Vpn && !WantVpn) return "VPN выключен";
            if (mode==RouteMode.Zapret && !WantZapret) return "Zapret выключен";
            if (service && draft.PersonalMode(domain)!=RouteMode.Default) return "Личное правило";
            return null;
        }
        UIElement RoutesPage()
        {
            if (!Ready) return Card(Stack(Text("Подключи набор Flowseal",19,null),new Border {Height=10},
                Wide("Открыть мастер настройки",StartSetup,true)));

            string root=Root;
            var draft=new DomainRoutes(root);
            var plan=ReadRoutePlan(root);
            Func<string,RouteMode> pathFor=d=>plan.Resolve(draft,d);
            var layout=new DockPanel();
            var content=new StackPanel();
            var rows=new StackPanel();
            var message=Text("",14,Muted);
            var expanded=new HashSet<string>();
            if (previewExpandRoutes) expanded.Add("YouTube");
            RoutesTab tab=previewRegistries ? RoutesTab.Registries : previewPersonalRoutes ? RoutesTab.Personal : RoutesTab.Services;
            var presetsButton=Button("Сервисы",()=>{},false,false);
            var domainsButton=Button("Мои домены",()=>{},false,false);
            var registriesButton=Button("Реестры",()=>{},false,false);
            var search=new TextBox {Tag="Поиск сервиса",Margin=new Thickness(0,0,0,10)};
            var editor=new TextBox {Tag="Домен или ссылка",Margin=new Thickness(0,0,0,8)};
            var choices=new[]{RouteMode.Zapret,RouteMode.Exclude,RouteMode.Vpn};
            var entryMode=new ComboBox {ItemsSource=choices.Select(RouteLabel).ToArray(),SelectedIndex=0,Margin=new Thickness(0,0,8,0)};
            System.Windows.Automation.AutomationProperties.SetName(entryMode,"Правило для нового домена");
            var add=Button("Добавить",()=>{},false,false);
            add.Margin=new Thickness(0);
            var entryActions=new DockPanel();
            DockPanel.SetDock(add,Dock.Right); entryActions.Children.Add(add); entryActions.Children.Add(entryMode);
            var entry=Card(Stack(editor,entryActions)); entry.Padding=new Thickness(10); entry.Margin=new Thickness(0,0,0,10);
            var selector=ButtonGrid(3,presetsButton,domainsButton,registriesButton);
            var categories=RouteCatalog.All.GroupBy(p=>p.Category).ToArray();
            var category=new ComboBox {
                ItemsSource=new[]{"Все сервисы · "+RouteCatalog.All.Length}.Concat(categories.Select(g=>g.Key+" · "+g.Count())).ToArray(),
                SelectedIndex=0,Margin=new Thickness(0,10,0,0)
            };
            System.Windows.Automation.AutomationProperties.SetName(category,"Категория сервисов");
            var header=Stack(search,selector,category); header.Margin=new Thickness(0,0,0,10);
            DockPanel.SetDock(header,Dock.Top); layout.Children.Add(header);
            content.Children.Add(entry); content.Children.Add(rows);

            var save=Button("Сохранить изменения",()=>{},true,false);
            var reset=Button("Отменить правки",()=>{},false,false);
            var footer=Stack(message,new Border {Height=8},ButtonGrid(2,save,reset));
            footer.Margin=new Thickness(0,10,0,0);
            DockPanel.SetDock(footer,Dock.Bottom); layout.Children.Add(footer);
            var scroll=(ScrollViewer)Scroll(content); layout.Children.Add(scroll);
            const int pageSize=32;
            int limit=pageSize;


            Action render=null;
            Func<bool> pendingEntry=()=>!String.IsNullOrWhiteSpace(editor.Text);
            Action<string> showError=error=>{
                message.Foreground=Color("#F3B8A7");
                message.Text=error;
            };
            Action refresh=()=>{
                bool unsaved=draft.Dirty || pendingEntry();
                save.IsEnabled=unsaved; reset.IsEnabled=unsaved;
                add.IsEnabled=pendingEntry();
                footer.Visibility=tab!=RoutesTab.Registries || unsaved ? Visibility.Visible : Visibility.Collapsed;
                message.Foreground=Muted;
                message.Text=unsaved ? "Есть несохранённые изменения" : tab==RoutesTab.Personal ? "Мои домены · "+draft.Personal.Count() :
                    plan.LegacyService && draft.Services.Any() ? "Для правил сервисов переустанови службу Zapret." : "Маршруты при следующем подключении";
            };
            Func<bool> stageEntry=()=>{
                if (!pendingEntry()) return true;
                string domain=DomainRoutes.Normalize(editor.Text);
                if (domain==null) { showError("Введи домен или ссылку, например example.org."); editor.Focus(); return false; }
                try { draft.Set(new[]{domain},choices[entryMode.SelectedIndex]); }
                catch (InvalidDataException error) { showError(error.Message); editor.Focus(); return false; }
                editor.Clear();
                search.Clear();
                return true;
            };
            Func<bool> commit=()=>{
                NeedBundle();
                if (busy) throw new InvalidOperationException("Дождись завершения текущей проверки и нажми «Сохранить изменения» снова.");
                if (!AutoStart.SamePath(Root,root)) throw new InvalidOperationException("Набор изменился. Открой вкладку заново.");
                if (!stageEntry()) return false;
                bool changed=draft.Dirty;
                if (!preview || previewPersonalRoutes) draft.Save();
                draft=new DomainRoutes(root); render();
                message.Foreground=Accent;
                message.Text=changed ? "Сохранено. Переподключись на главной, чтобы применить правила." : "Правило уже сохранено.";
                if (draft.Configured.Any(d=>draft.Mode(d)==RouteMode.Vpn) && vpnProfiles.Current==null)
                    message.Text="Сохранено. Для маршрутов VPN выбери сервер на главной.";
                if (plan.LegacyService && draft.Services.Any()) message.Text="Сохранено. Для правил сервисов переустанови службу Zapret.";
                if (changed) AddLog("Правила маршрутов сохранены.");
                return true;
            };
            leaveEditor=()=>{
                if (!draft.Dirty && !pendingEntry()) return true;
                var reply=MessageBox.Show(Window,"Сохранить изменения маршрутов?","Маршруты",MessageBoxButton.YesNoCancel);
                if (reply==MessageBoxResult.Cancel) return false;
                if (reply==MessageBoxResult.No) return true;
                try { return commit(); }
                catch (Exception error) { showError(error.Message); return false; }
            };
            Action<string,string[]> edit=(title,domains)=>{
                bool service=tab==RoutesTab.Services;
                var values=domains.Select(d=>service ? draft.ServiceMode(d) : draft.PersonalMode(d)).Distinct().ToArray();
                int personal=service ? domains.Count(d=>draft.PersonalMode(d)!=RouteMode.Default) : 0;
                string state=String.Join(" · ",domains.GroupBy(pathFor).Select(g=>RouteLabel(g.Key)+(domains.Length==1 ? "" : " ("+g.Count()+")")));
                ShowRouteOptions(title,domains,state,values.Length==1 ? (RouteMode?)values[0] : null,service,personal,mode=>{
                    if (service) draft.SetService(domains,mode);
                    else draft.Set(domains,mode);
                    render();
                });
            };
            render=()=>{
                double offset=scroll.VerticalOffset;
                entry.Visibility=tab==RoutesTab.Personal ? Visibility.Visible : Visibility.Collapsed;
                category.Visibility=tab==RoutesTab.Services ? Visibility.Visible : Visibility.Collapsed;
                search.Visibility=tab==RoutesTab.Registries ? Visibility.Collapsed : Visibility.Visible;
                presetsButton.Style=(Style)Window.FindResource(tab==RoutesTab.Services ? "Primary" : "Tonal");
                domainsButton.Style=(Style)Window.FindResource(tab==RoutesTab.Personal ? "Primary" : "Tonal");
                registriesButton.Style=(Style)Window.FindResource(tab==RoutesTab.Registries ? "Primary" : "Tonal");
                search.Tag=tab==RoutesTab.Services ? "Поиск сервиса или домена" : "Поиск по моим доменам";
                string query=search.Text.Trim();
                rows.Children.Clear();
                if (tab==RoutesTab.Registries) {
                    var registries=RegistryCard(root);
                    rows.Children.Add(registries);
                } else if (tab==RoutesTab.Services) {
                    string selectedCategory=category.SelectedIndex>0 ? categories[category.SelectedIndex-1].Key : null;
                    var matches=RouteCatalog.Filter(selectedCategory,query).ToArray();
                    string section=null;
                    foreach (var group in matches.Take(limit)) {
                        if (selectedCategory==null && query.Length==0) {
                            string heading=group.Popular ? "Популярные" : group.Category;
                            if (heading!=section) {
                                var label=Label(heading.ToUpperInvariant());
                                label.Margin=new Thickness(2,section==null ? 0 : 10,0,8);
                                rows.Children.Add(label); section=heading;
                            }
                        }
                        AddRouteGroup(rows,group.Name,group.Domains,RouteSummary(group.Domains.Select(pathFor)),expanded,draft,pathFor,edit);
                    }
                    if (matches.Length>limit)
                        rows.Children.Add(Button("Показать ещё · "+(matches.Length-limit),()=>{ limit+=pageSize; render(); },false,false));
                } else {
                    var domains=draft.Personal.Where(domain=>domain.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                    foreach (var domain in domains.Take(limit)) AddRouteRow(rows,domain,RouteHint(draft,domain,false),RouteLabel(pathFor(domain)),()=>edit(domain,new[]{domain}));
                    if (domains.Length>limit) rows.Children.Add(Button("Показать ещё · "+(domains.Length-limit),()=>{ limit+=pageSize; render(); },false,false));
                }
                if (rows.Children.Count==0) rows.Children.Add(Card(Text(query.Length>0 ? "Совпадений нет" : "Здесь появятся домены, которые ты добавишь вручную.",16,Muted)));
                scroll.ScrollToVerticalOffset(offset);
                refresh();
            };
            Action<RoutesTab> selectTab=next=>{
                if (tab==RoutesTab.Registries && next!=tab) plan=ReadRoutePlan(root);
                tab=next; limit=pageSize; search.Clear(); render(); scroll.ScrollToTop();
            };
            presetsButton.Click+=(s,e)=>selectTab(RoutesTab.Services);
            domainsButton.Click+=(s,e)=>selectTab(RoutesTab.Personal);
            registriesButton.Click+=(s,e)=>selectTab(RoutesTab.Registries);
            Action filter=()=>{ limit=pageSize; render(); scroll.ScrollToTop(); };
            category.SelectionChanged+=(s,e)=>filter();
            search.TextChanged+=(s,e)=>filter();
            editor.TextChanged+=(s,e)=>refresh();
            Action addDomain=()=>{
                if (SweepLocked || !pendingEntry() || !stageEntry()) return;
                render();
                scroll.ScrollToTop();
                message.Text=draft.Dirty ? "Правила готовы. Нажми «Сохранить изменения»." : "Такое правило уже сохранено.";
            };
            add.Click+=(s,e)=>addDomain();
            editor.KeyDown+=(s,e)=>{ if (e.Key==Key.Enter) { e.Handled=true; addDomain(); } };
            save.Click+=(s,e)=>{ if (!SweepLocked) try { commit(); } catch (Exception error) { showError(error.Message); } };
            reset.Click+=(s,e)=>{ draft=new DomainRoutes(root); editor.Clear(); render(); };
            render();
            if (previewPersonalRoutes) {
                const string example="preview-route.example";
                editor.Text=example;
                save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (draft.Dirty || new DomainRoutes(root).Mode(example)!=RouteMode.Zapret) throw new InvalidOperationException("Не удалось сохранить личный домен из поля ввода.");
                editor.Text=example; entryMode.SelectedIndex=1;
                add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (draft.Dirty || new DomainRoutes(root).Mode(example)!=RouteMode.Exclude) throw new InvalidOperationException("Не удалось сохранить изменённое правило домена.");
                editor.Text=example; entryMode.SelectedIndex=2;
                save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (draft.Dirty || new DomainRoutes(root).Mode(example)!=RouteMode.Vpn) throw new InvalidOperationException("Не удалось сохранить маршрут VPN.");
            }
            return layout;
        }

        Border RegistryCard(string root)
        {
            var info=Text("",14,Muted);
            var status=Text("",14,Accent);
            status.Visibility=Visibility.Collapsed;
            status.Margin=new Thickness(0,10,0,0);
            var toggle=new CheckBox();
            var meter=new WaveIndicator { IsIndeterminate=true, Visibility=Visibility.Collapsed, Margin=new Thickness(0,8,0,8) };
            Action refresh=()=>{
                bool ready=RegistryRoutes.Available(root);
                toggle.IsEnabled=ready && !busy;
                toggle.IsChecked=RegistryRoutes.Enabled(root);
                string path=RegistryRoutes.Cache(root);
                info.Text=ready ? File.ReadLines(path).Count().ToString("N0")+" доменов · загружен "+File.GetLastWriteTime(path).ToString("dd.MM.yyyy") : "Список ещё не загружен.";
            };
            toggle.Click+=(s,e)=>{
                status.Visibility=Visibility.Visible;
                try {
                    if (busy) throw new InvalidOperationException("Дождись завершения текущей операции.");
                    EnsureRegistryEditable(root);
                    if (!preview) RegistryRoutes.SetEnabled(root,toggle.IsChecked==true);
                    status.Text="Изменения вступят в силу при следующем запуске стратегии. Для службы переустанови её.";
                } catch (Exception error) { status.Text=error.Message; }
                refresh();
            };
            var update=Button(RegistryRoutes.Available(root) ? "Обновить список" : "Загрузить список",()=>{},true,false);
            update.Click+=async (s,e)=>{
                if (busy || preview) return;
                status.Visibility=Visibility.Visible;
                update.IsEnabled=false; toggle.IsEnabled=false; meter.Visibility=Visibility.Visible; status.Text="Загружаем Re:filter…";
                try {
                    await Guard(async token=>{
                        EnsureRegistryEditable(root);
                        var domains=await RegistryRoutes.Download(token);
                        token.ThrowIfCancellationRequested();
                        EnsureRegistryEditable(root);
                        Bundle.WriteBackup(RegistryRoutes.Cache(root),String.Join("\n",domains)+"\n");
                        status.Text=RegistryRoutes.Enabled(root) ? "Список обновлён." : "Список загружен. Включи его, чтобы применить.";
                    },false);
                } finally {
                    update.Content=RegistryRoutes.Available(root) ? "Обновить список" : "Загрузить список";
                    meter.Visibility=Visibility.Collapsed; update.IsEnabled=true; refresh();
                    if (status.Text=="Загружаем Re:filter…") status.Text="Список не обновился. Попробуй ещё раз.";
                }
            };
            refresh();
            var source=Button("Репозиторий Re:filter ↗",()=>Process.Start(RegistryRoutes.SourcePage),false,false);
            source.Margin=new Thickness(0);
            return Card(Stack(Label("РЕЕСТРЫ БЛОКИРОВОК"),Text("Re:filter",20,null),new Border {Height=6},
                Text("Обновляемая выборка доменов из списка блокировок РФ.",14,Muted),new Border {Height=8},info,new Border {Height=14},
                ToggleRow("Использовать список","Личные правила имеют приоритет. Записи источника можно включать только целиком.",toggle),
                new Border {Height=12},update,meter,source,status));
        }

        void EnsureRegistryEditable(string root)
        {
            if (!Ready || !AutoStart.SamePath(Root,root)) throw new InvalidOperationException("Выбран другой набор. Открой вкладку заново.");
            if (engine.Running || Engine.ServiceMatches(root) && Engine.ServiceState()=="Running")
                throw new InvalidOperationException("Останови текущую стратегию Zapret Desktop, чтобы обновить список.");
        }

        DockPanel RouteRow(string title,string hint,string status)
        {
            var label=Text(title,16,null);
            label.TextTrimming=TextTrimming.CharacterEllipsis; label.TextWrapping=TextWrapping.NoWrap;
            var left=Stack(label);
            if (hint!=null) left.Children.Add(Text(hint,13,Muted));
            var chip=new Border { Background=(Brush)Window.FindResource("TonalBrush"),CornerRadius=new CornerRadius(6),
                Padding=new Thickness(8,5,8,5),Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center,Child=Text(status,12,Accent) };
            var row=new DockPanel { ToolTip=title };
            DockPanel.SetDock(chip,Dock.Right); row.Children.Add(chip); row.Children.Add(left);
            return row;
        }
        void AddRouteRow(StackPanel rows,string title,string hint,string status,Action select)
        {
            var button=Button("",select,false,false);
            System.Windows.Automation.AutomationProperties.SetName(button,title+" · "+status);
            button.Content=RouteRow(title,hint,status); button.HorizontalContentAlignment=HorizontalAlignment.Stretch; button.Padding=new Thickness(12,9,12,9);
            button.Margin=new Thickness(0,0,0,6); rows.Children.Add(button);
        }

        void AddRouteGroup(StackPanel rows,string title,string[] domains,string status,HashSet<string> expanded,DomainRoutes draft,Func<string,RouteMode> pathFor,Action<string,string[]> edit)
        {
            int last=domains.Length%10;
            string unit=domains.Length%100>=11 && domains.Length%100<=14 ? "доменов" :
                last==1 ? "домен" : last>=2 && last<=4 ? "домена" : "доменов";
            string hint=domains.Length+" "+unit;
            if (!WantVpn && domains.Any(d=>draft.Mode(d)==RouteMode.Vpn)) hint+=" · VPN выключен";
            else if (!WantZapret && domains.Any(d=>draft.Mode(d)==RouteMode.Zapret)) hint+=" · Zapret выключен";
            var group=new Expander { Header=RouteRow(title,hint,status), Foreground=Muted, HorizontalContentAlignment=HorizontalAlignment.Stretch };
            Action show=()=>{
                if (group.Content!=null) return;
                var list=Stack(Button("Правило для всего сервиса",()=>edit(title,domains),false,false));
                foreach (string domain in domains)
                    AddRouteRow(list,domain,RouteHint(draft,domain,true),RouteLabel(pathFor(domain)),()=>edit(domain,new[]{domain}));
                group.Content=list;
                FadeIn(list);
            };
            group.Expanded+=(s,e)=>{ expanded.Add(title); show(); };
            group.Collapsed+=(s,e)=>expanded.Remove(title);
            group.IsExpanded=expanded.Contains(title);
            if (group.IsExpanded) show();
            System.Windows.Automation.AutomationProperties.SetName(group,title+" · "+status);
            rows.Children.Add(new Border { Background=(Brush)Window.Resources["RaisedBrush"], CornerRadius=new CornerRadius(8),
                Padding=new Thickness(12,5,12,5), Margin=new Thickness(0,0,0,6), Child=group });
        }

        void ShowRouteOptions(string title,string[] domains,string state,RouteMode? rule,bool service,int personal,Action<RouteMode> changed)
        {
            string hint=WantZapret && WantVpn ? "Автовыбор учитывает настройки VPN и списки Zapret." :
                WantVpn ? "В режиме «VPN» правило «Через Zapret» даёт прямое подключение." :
                "В режиме «Zapret» адреса с правилом «Через VPN» открываются напрямую.";
            var panel=Stack(Text("При следующем подключении",14,Muted),Text(state,16,Accent),new Border {Height=8},
                Text(hint,14,Muted),new Border {Height=12});
            Window dialog=null;
            foreach (var mode in new[]{RouteMode.Zapret,RouteMode.Vpn,RouteMode.Exclude,RouteMode.Default}) {
                var picked=mode;
                string label=mode==RouteMode.Default ? (service ? "Автовыбор" : "Убрать из моих доменов") : RouteLabel(mode);
                panel.Children.Add(Button(label,()=>{ changed(picked); dialog.Close(); },rule==mode,false));
            }
            if (personal>0) panel.Children.Add(Text("Правила из «Моих доменов» имеют приоритет.",14,Muted));
            panel.Children.Add(new Expander {Header=Text("Домены · "+domains.Length,15,null),
                Content=Text(String.Join(Environment.NewLine,domains),14,Muted),Foreground=Muted,Margin=new Thickness(0,10,0,0)});
            dialog=Surface(title,panel,null);
            dialog.ShowDialog();
        }
    }
}
