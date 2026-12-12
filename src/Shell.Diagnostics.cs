using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ZapretDesktop
{
    public sealed partial class Shell
    {
        sealed class Finding
        {
            internal string Group,Title,Detail;
            internal bool? Good;
            internal Finding(string group,string title,string detail,bool? good) { Group=group; Title=title; Detail=detail; Good=good; }
        }
        static List<Finding> DiagnosticPreview()
        {
            return new List<Finding> {
                new Finding("Совместимость","Сторонний VPN","Обнаружена активная VPN-служба. Для проверки временно отключи её в исходном приложении.",false),
                new Finding("Совместимость","AdGuard","Активный процесс не найден.",true),
                new Finding("Совместимость","Другие сборки Zapret","Конфликтов не найдено.",true),
                new Finding("Система","Служба BFE","Служба работает.",true),
                new Finding("Система","Защищённый DNS","Есть настройки DoH.",true),
                new Finding("Система","Параметры TCP","Снимок текущих параметров.",null),
                new Finding("VPN","Kill Switch","Выключен.",null)
            };
        }
        UIElement DiagnosticsCards(List<Finding> checks)
        {
            var content=new StackPanel();
            int warnings=checks.Count(c=>c.Good==false), passed=checks.Count(c=>c.Good==true);
            var summary=Stack(Text(warnings==0 ? "Явных конфликтов нет" : "Стоит проверить · "+warnings,19,warnings==0 ? Accent : Color("#FFCA8A")),
                new Border {Height=6},Text("Всего "+checks.Count+"   ·   В норме "+passed+"   ·   Справка "+(checks.Count-passed-warnings),14,Muted));
            var card=Card(summary); card.Padding=new Thickness(16); content.Children.Add(card); Gap(content,12);
            var rows=new StackPanel();
            var all=Button("Все проверки",()=>{},true,false);
            var issues=Button("Замечания · "+warnings,()=>{},false,false);
            content.Children.Add(ButtonGrid(2,all,issues)); content.Children.Add(rows);
            Action<bool> draw=only=>{
                all.Style=(Style)Window.FindResource(only ? "Tonal" : "Primary");
                issues.Style=(Style)Window.FindResource(only ? "Primary" : "Tonal");
                rows.Children.Clear();
                foreach (var group in checks.Where(x=>!only || x.Good==false).GroupBy(x=>x.Group).OrderByDescending(g=>g.Count(x=>x.Good==false))) {
                    Gap(rows,18); rows.Children.Add(Label(group.Key.ToUpperInvariant()));
                    foreach (var f in group.OrderByDescending(x=>x.Good==false)) {
                        var tint=f.Good==true ? Accent : f.Good==false ? Color("#FFCA8A") : Muted;
                        var mark=Text(f.Good==true ? "✓" : f.Good==false ? "!" : "i",15,tint);
                        mark.HorizontalAlignment=HorizontalAlignment.Center; mark.VerticalAlignment=VerticalAlignment.Center;
                        var icon=new Border { Width=24,Height=24,CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1),
                            BorderBrush=tint,Child=mark,Margin=new Thickness(0,0,10,0) };
                        var heading=new DockPanel(); heading.Children.Add(icon);
                        var title=Text(f.Title,15,null); title.VerticalAlignment=VerticalAlignment.Center; heading.Children.Add(title);
                        var detail=Text(f.Detail,14,Muted); detail.Margin=new Thickness(6,9,6,6);
                        var row=new Expander { Header=heading,Content=detail,IsExpanded=f.Good==false,Foreground=Muted,HorizontalContentAlignment=HorizontalAlignment.Stretch };
                        var box=Card(row); box.Padding=new Thickness(10,9,10,9); box.Margin=new Thickness(0,0,0,6); rows.Children.Add(box);
                    }
                }
                if (rows.Children.Count==0) { Gap(rows,16); rows.Children.Add(Text("Замечаний нет",16,Accent)); }
            };
            all.Click+=(s,e)=>draw(false); issues.Click+=(s,e)=>draw(true); draw(false);
            return content;
        }

        static bool HasProcess(string name)
        {
            var processes=Process.GetProcessesByName(name);
            foreach (var p in processes) p.Dispose();
            return processes.Length!=0;
        }
        static List<Finding> InspectMachine(string root,bool ready,bool owned,bool ownVpn,CancellationToken token)
        {
            var list=new List<Finding>();
            const string system="Windows и сеть", services="Совместимость", bundle="Набор Flowseal";
            Action<string,string,string,bool?> add=(group,title,detail,good)=>list.Add(new Finding(group,title,detail,good));
            Action<string,string,Action> inspect=(group,title,read)=>{
                token.ThrowIfCancellationRequested();
                try { read(); }
                catch (Exception) { add(group,title,"Windows не предоставила сведения. Состояние неизвестно.",null); }
            };
            add(system,"Права администратора",Engine.IsAdmin ? "Системные операции доступны." : "Перезапусти приложение с правами администратора.",Engine.IsAdmin);
            inspect(system,"Базовая фильтрация Windows",()=>{
                using (var bfe=new ServiceController("BFE")) {
                    bool running=bfe.Status==ServiceControllerStatus.Running;
                    add(system,"Служба BFE",running ? "Базовая фильтрация Windows работает." : "Запусти службу BFE. От неё зависят WinDivert и Kill Switch.",running);
                }
            });
            inspect(system,"Системный прокси",()=>{
                using (var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings")) {
                    bool proxy=Convert.ToInt32(key.GetValue("ProxyEnable",0))!=0 || !String.IsNullOrEmpty(key.GetValue("AutoConfigURL") as string);
                    add(system,"Системный прокси",proxy ? "Включён прокси или сценарий настройки. Проверь «Сеть и Интернет → Прокси-сервер»." : "Ручной прокси и сценарий настройки выключены.",!proxy);
                }
            });
            inspect(system,"Защищённый DNS",()=>{
                var adapters=NetworkInterface.GetAllNetworkInterfaces().Where(a=>a.OperationalStatus==OperationalStatus.Up && a.NetworkInterfaceType!=NetworkInterfaceType.Loopback).ToArray();
                add(system,"Сетевые адаптеры","Активных интерфейсов: "+adapters.Length+".",adapters.Length>0);
                bool doh=false; int read=0;
                foreach (var a in adapters) foreach (var v6 in new[]{false,true}) {
                    try {
                        var state=InterfaceDns.Read(new Guid(a.Id),v6);
                        doh|=state.ServerProperties.Concat(state.ProfileServerProperties).Any(p=>(p.Flags & 3)==1 || !String.IsNullOrEmpty(p.Template)); read++;
                    } catch (Exception) { }
                }
                add(system,"Защищённый DNS",doh ? "Обнаружена настройка DoH на активном адаптере. Это не проверка шифрования каждого запроса." :
                    read==0 ? "Параметры DoH недоступны на этом компьютере." : "На активных адаптерах настройка DoH не найдена. При проблемах с DNS открой «Zapret → Защищённый DNS».",
                    read==0 ? (bool?)null : doh);
            });
            inspect(system,"Файл hosts",()=>{
                bool youtube=File.ReadLines(Path.Combine(Environment.SystemDirectory,"drivers","etc","hosts"))
                    .Any(l=>Regex.IsMatch(l.Split('#')[0],@"\s(?:[\w.-]+\.)?(youtube\.com|youtu\.be)(?:\s|$)",RegexOptions.IgnoreCase));
                add(system,"YouTube в hosts",youtube ? "В hosts закреплены адреса YouTube. Если видео не грузятся, проверь эти записи." : "Фиксированных адресов YouTube нет.",!youtube);
            });
            string stateName=Engine.ServiceState();
            bool ours=ready && stateName!="NotInstalled" && Engine.ServiceMatches(root);
            add(bundle,"Служба Zapret",ServiceLabel(stateName)+(stateName!="NotInstalled" && !ours ? ". Привязана к другой папке. Проверь выбор набора." : "."),
                stateName=="NotInstalled" ? (bool?)null : ours);
            bool external=!owned && !(ours && stateName=="Running") && Engine.AnyWinws();
            add(services,"Другие сборки Zapret",external ? "Уже работает winws или winws2. Отключи обход в приложении, из которого он запущен." : "Внешний процесс не обнаружен.",!external);
            inspect(services,"Службы и приложения",()=>{
                var running=new List<string>();
                var all=ServiceController.GetServices();
                try { foreach (var service in all) {
                    try { if (service.Status==ServiceControllerStatus.Running) running.Add(service.ServiceName+" "+service.DisplayName); }
                    catch (InvalidOperationException) {}
                }} finally { foreach (var svc in all) svc.Dispose(); }
                Action<string,string,bool> check=(name,pattern,process)=>{
                    bool found=process || running.Any(v=>Regex.IsMatch(v,pattern,RegexOptions.IgnoreCase));
                    add(services,name,found ? "Обнаружена активность. Если соединение нестабильно, временно отключи сетевую фильтрацию в этой программе и сравни результат." : "Активных конфликтов не найдено.",!found);
                };
                check("AdGuard","Adguard",HasProcess("AdguardSvc"));
                check("Killer Network","Killer",false);
                check("Intel Connectivity","Intel.*Connectivity.*Network",false);
                check("Check Point","TracSrvWrapper|EPWD",false);
                check("SmartByte","SmartByte",false);
                check("Другие службы обхода",@"\b(GoodbyeDPI|discordfix_zapret|winws[12]|netzapret)\b",HasProcess("GoodbyeDPI"));
                check("Сторонний VPN","VPN|HappService|WireGuard|Tailscale",HasProcess("Happ") || !ownVpn && HasProcess("sing-box"));
            });
            inspect(bundle,"Драйвер WinDivert",()=>{
                var drivers=ServiceController.GetDevices();
                try {
                    var found=drivers.Where(d=>d.ServiceName.StartsWith("WinDivert",StringComparison.OrdinalIgnoreCase)).ToArray();
                    var active=found.Where(d=>d.Status!=ServiceControllerStatus.Stopped).ToArray();
                    bool conflict=active.Length>1 || active.Any(d=>d.Status==ServiceControllerStatus.StopPending);
                    add(bundle,"Драйвер WinDivert",conflict ? "Несколько активных драйверов или зависшая остановка. Закрой другие программы обхода и перезагрузи ПК." :
                        active.Length==0 ? "Драйвер сейчас не активен. Это нормально до запуска Zapret." : "Активен один драйвер.",conflict ? (bool?)false : null);
                } finally { foreach (var d in drivers) d.Dispose(); }
            });
            if (ready) {
                add(bundle,"Версия Flowseal",Bundle.Version(root),true);
                bool path=Regex.IsMatch(root,@"(?i)\bOneDrive\b|\p{IsCyrillic}");
                add(bundle,"Расположение папки",path ? @"В пути есть кириллица или OneDrive. Если запуск не удаётся, попробуй C:\Zapret." : "Нет кириллицы и OneDrive.",!path);
                foreach (var file in new[]{Path.GetFileName(Bundle.EnginePath(root)),"WinDivert.dll","WinDivert64.sys","cygwin1.dll"}) {
                    bool exists=File.Exists(Path.Combine(root,"bin",file));
                    add(bundle,file,exists ? "Файл найден." : "Файл отсутствует. Распакуй официальный набор повторно.",exists);
                }
                try { Bundle.ValidateForSetup(root); add(bundle,"Стратегии и пакеты","Структура набора проверена.",true); }
                catch (Exception) { add(bundle,"Стратегии и пакеты","Проверь целостность набора в мастере настройки.",false); }
                if (Bundle.IsV2(root)) add(bundle,"YouTube WS",Flowseal2.YoutubeMode(root),null);
                var routes=new DomainRoutes(root);
                add("VPN","Маршруты VPN","Доменов с явным правилом VPN: "+routes.Configured.Count(d=>routes.Mode(d)==RouteMode.Vpn)+".",null);
            } else add(bundle,"Набор Flowseal","Выбери папку в мастере настройки.",false);
            try { VpnCore.VerifyBundle(); add("VPN","Встроенные ядра","Контрольные суммы sing-box и Xray совпадают.",true); }
            catch (Exception) { add("VPN","Встроенные ядра","Встроенные файлы повреждены. Замени EXE.",false); }
            return list;
        }
        async Task Diagnostics(CancellationToken token)
        {
            string root=Root; bool ready=Ready,owned=engine.Running,active=vpn.Running;
            var checks=await Task.Run(()=>InspectMachine(root,ready,owned,active,token),token);
            checks.Add(new Finding("VPN","Kill Switch",vpn.Locked ? "Защита активна." : vpnProfiles.KillSwitch ? "Включится при запуске VPN." : "Выключен.",null));
            if (WantVpn && vpnProfiles.Current==null) checks.Add(new Finding("VPN","Сервер не выбран","Открой нижнюю карточку на главной и выбери сервер.",false));
            try {
                string tcp=await Engine.RunTool("netsh.exe",new[]{"interface","tcp","show","global"},token);
                var match=Regex.Match(tcp,@"(?im)^[^\r\n:]*(?:timestamps|метк[аи] времени|1323)[^:]*:\s*([^\r\n]+)");
                bool on=Regex.IsMatch(match.Groups[1].Value,@"(?i)enabled|включ");
                checks.Add(new Finding("Windows и сеть","Метки времени TCP",!match.Success ? "Не удалось определить параметр. См. сведения TCP." : on ?
                    "Метки времени включены." : "Явное включение не обнаружено. При старте стратегии приложение запросит включение этого параметра.",match.Success ? (bool?)on : null));
                checks.Add(new Finding("Windows и сеть","Параметры TCP",tcp.Trim(),null));
            } catch (OperationCanceledException) { throw; }
            catch { checks.Add(new Finding("Windows и сеть","Параметры TCP","Не удалось прочитать параметры.",null)); }
            var content=Stack(DiagnosticsCards(checks)); Gap(content,14);
            content.Children.Add(Button("Скопировать отчёт",()=>Clipboard.SetText(String.Join(Environment.NewLine,checks.Select(f=>
                (f.Good==true ? "[+] " : f.Good==false ? "[!] " : "[i] ")+f.Title+" — "+f.Detail))),false,false));
            AddLog("Диагностика завершена без изменения настроек."); Surface("Диагностика",content,null).ShowDialog();
        }
    }
}
