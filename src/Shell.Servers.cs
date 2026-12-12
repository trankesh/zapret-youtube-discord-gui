using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace ZapretDesktop
{
    public sealed partial class Shell
    {
        Grid modeButtons;
        CheckBox killToggle;
        string ChosenMode { get { return settings.ConnectionMode ?? (vpnProfiles.Current==null ? "Zapret" : "Both"); } }
        bool WantVpn { get { return ChosenMode!="Zapret"; } }
        bool WantZapret { get { return ChosenMode!="Vpn"; } }
        Border ConnectionModes(Action changed)
        {
            var track=modeButtons=new Grid { Height=36 };
            var offset=new TranslateTransform();
            var highlight=new Border { Background=(Brush)Window.FindResource("TonalBrush"),CornerRadius=new CornerRadius(7),
                HorizontalAlignment=HorizontalAlignment.Left,IsHitTestVisible=false,RenderTransform=offset };
            Grid.SetColumnSpan(highlight,3); track.Children.Add(highlight);
            Action<RadioButton,bool> move=(choice,animate)=>{
                if (choice.ActualWidth<=0) return;
                double start=offset.X, end=choice.TranslatePoint(new Point(),track).X;
                highlight.Width=choice.ActualWidth;
                offset.BeginAnimation(TranslateTransform.XProperty,null);
                offset.X=end;
                if (animate && SystemParameters.ClientAreaAnimation && Math.Abs(start-end)>0.5)
                    offset.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(240)) {
                        EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut },FillBehavior=FillBehavior.Stop
                    });
            };
            Action<string,string,string,string> segment=(value,label,hint,icon)=>{
                var button=new RadioButton { Name=value,Content=label,Tag=Geometry.Parse(icon),ToolTip=hint,IsChecked=ChosenMode==value,
                    Style=(Style)Window.FindResource("ConnectionSegment") };
                System.Windows.Automation.AutomationProperties.SetName(button,hint);
                Grid.SetColumn(button,track.ColumnDefinitions.Count);
                track.ColumnDefinitions.Add(new ColumnDefinition());
                track.Children.Add(button);
                button.SizeChanged+=(s,e)=>{ if (button.IsChecked==true) move(button,false); };
                button.Checked+=(s,e)=>{
                    if (ChosenMode==value) return;
                    string previous=settings.ConnectionMode;
                    settings.ConnectionMode=value;
                    try { Save(); }
                    catch (Exception error) {
                        settings.ConnectionMode=previous;
                        track.Children.OfType<RadioButton>().First(b=>b.Name==ChosenMode).IsChecked=true;
                        MessageBox.Show(Window,error.Message,"Zapret"); return;
                    }
                    move(button,true); changed(); RefreshStatus();
                };
            };
            segment("Zapret","Zapret","Только Zapret","M14 2 L4 14 H11 L10 22 L20 10 H13 Z");
            segment("Vpn","VPN","Только VPN","M12 2 L20 5 V11 Q20 18 12 22 Q4 18 4 11 V5 Z M9 12 L11 14 L15.5 9.5");
            segment("Both","Вместе","Zapret и VPN","M12 3 L22 8 L12 13 L2 8 Z M2 12 L12 17 L22 12 M2 16 L12 21 L22 16");
            return new Border { Width=294,Padding=new Thickness(3),CornerRadius=new CornerRadius(10),
                Background=(Brush)Window.FindResource("ContainerBrush"),Child=track,HorizontalAlignment=HorizontalAlignment.Center };
        }
        internal void PreviewMode(string mode)
        {
            if (!preview) throw new InvalidOperationException();
            var page=homeRoot;
            var position=connect.TranslatePoint(new Point(),Window);
            var buttons=modeButtons.Children.OfType<RadioButton>().ToArray();
            buttons.Single(b=>b.Name==mode).IsChecked=true;
            Window.UpdateLayout();
            if (ChosenMode!=mode || buttons.Count(b=>b.IsChecked==true)!=1 || page!=homeRoot ||
                (connect.TranslatePoint(new Point(),Window)-position).Length>1 ||
                gameToggle.IsVisible!=WantZapret || !WantZapret && pickerTitle.Text!=ServerName(vpnProfiles.Current) ||
                !(WantZapret ? statusFlag : titleFlag).IsVisible || (WantZapret ? titleFlag : statusFlag).IsVisible ||
                ServerName(vpnProfiles.Current)!="Финляндия")
                throw new InvalidOperationException("Ошибка при смене режима подключения: "+mode);
        }

        static readonly Dictionary<string,BitmapImage> FlagsCache=new Dictionary<string,BitmapImage>();
        internal static string Country(string name)
        {
            var flag=Regex.Match(name,@"(?:\uD83C[\uDDE6-\uDDFF]){2}");
            if (flag.Success) return new string(new[]{(char)('A'+flag.Value[1]-0xDDE6),(char)('A'+flag.Value[3]-0xDDE6)});
            var code=Regex.Match(name.Trim(),@"^(?:\[|\()?([A-Z]{2})(?:\b|[_0-9])");
            if (code.Success) return code.Groups[1].Value=="UK" ? "GB" : code.Groups[1].Value;
            foreach (var pair in Regions.Value)
                if (name.IndexOf(pair.Key,StringComparison.OrdinalIgnoreCase)>=0) return pair.Value;
            return "";
        }
        static readonly Lazy<KeyValuePair<string,string>[]> Regions=new Lazy<KeyValuePair<string,string>[]>(()=>{
            var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures)) {
                try {
                    var r=new RegionInfo(culture.Name);
                    names[r.DisplayName]=names[r.EnglishName]=r.TwoLetterISORegionName;
                } catch (ArgumentException) {}
            }
            names["Нидерланды"]="NL"; names["Германия"]="DE"; names["Финляндия"]="FI";
            return names.OrderByDescending(x=>x.Key.Length).ToArray();
        });
        static readonly Dictionary<string,string> CountryCache=new Dictionary<string,string>();
        static string ServerName(VpnNode node)
        {
            string name=Regex.Replace(node.Name,@"(?:\uD83C[\uDDE6-\uDDFF]){2}","").Trim();
            string code=node.CountryCode ?? Country(node.Name);
            if (code.Length!=2) return name.Length==0 ? node.Name : name;
            if (name.Trim('[',']','(',')').Equals(code,StringComparison.OrdinalIgnoreCase) || name=="") {
                if (code=="FI") return "Финляндия";
                try { return new RegionInfo(code).DisplayName; }
                catch (ArgumentException) { return code; }
            }
            return name;
        }
        static BitmapImage ServerFlag(string name)
        {
            string code;
            if (!CountryCache.TryGetValue(name,out code)) CountryCache[name]=code=Country(name);
            if (code=="") return null;
            BitmapImage image;
            if (!FlagsCache.TryGetValue(code,out image)) {
                using (var stream=typeof(Shell).Assembly.GetManifestResourceStream("Vpn.flags.zip"))
                using (var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
                    var entry=zip.GetEntry(code.ToLowerInvariant()+".png");
                    if (entry!=null) using (var input=entry.Open()) using (var bytes=new MemoryStream()) {
                        input.CopyTo(bytes); bytes.Position=0;
                        image=new BitmapImage(); image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad;
                        image.StreamSource=bytes; image.EndInit(); image.Freeze();
                    }
                }
                FlagsCache[code]=image;
            }
            return image;
        }
        readonly Dictionary<string,int> latencies=new Dictionary<string,int>();
        CancellationTokenSource latencyCheck;
        void CancelLatency()
        {
            var source=latencyCheck; latencyCheck=null;
            if (source!=null) source.Cancel();
        }

        void RenderServers(StackPanel list,string search,TextBlock title,TextBlock subtitle,Action render)
        {
            var selectedNode=vpnProfiles.Current;
            title.Text=selectedNode==null ? "Выбери сервер" : ServerName(selectedNode);
            subtitle.Text=vpn.Running ? "VPN включён" : WantVpn ? "Для следующего подключения" : "Выбран режим «Zapret»";
            var nodes=vpnProfiles.Sources.SelectMany(s=>s.Nodes.Select(n=>new { Node=n,Source=s.Name }))
                .Where(x=>String.IsNullOrWhiteSpace(search) || (x.Node.Name+" "+ServerName(x.Node)+" "+x.Node.CountryCode+" "+x.Source+" "+x.Node.Protocol).IndexOf(search.Trim(),StringComparison.OrdinalIgnoreCase)>=0)
                .OrderBy(x=>LatencyOrder(x.Node)).ToArray();
            if (vpnProfiles.Sources.Count>0) {
                var check=Button(latencyCheck==null ? "Проверить пинг" : "Остановить",()=>{},false,false);
                check.IsEnabled=nodes.Length>0 && !vpn.Engaged && !busy;
                check.Click+=async (s,e)=>{
                    if (latencyCheck!=null) { CancelLatency(); render(); return; }
                    if (!busy && !vpn.Engaged) await MeasureServers(nodes.Select(x=>x.Node).ToArray(),render);
                };
                list.Children.Add(ButtonGrid(2,check,Button("Подписки",()=>ShowSettings(SettingsTab.Vpn),false,false)));
                var info=Text(latencyCheck!=null ? "Проверяем серверы…" : vpn.Engaged ? "Для замера отключи VPN" :
                    latencies.Count==0 ? "TCP до сервера · для UDP используем ICMP" : "Сначала серверы с меньшей задержкой",13,Muted);
                info.Margin=new Thickness(4,8,4,10); list.Children.Add(info);
            } else {
                list.Children.Add(Button("Добавить подписку  →",()=>ShowSettings(SettingsTab.Vpn),true,false));
                return;
            }
            foreach (var row in nodes.Take(serverLimit)) {
                var item=row.Node; int ms;
                string delay=!latencies.TryGetValue(item.Key,out ms) ? "—" : ms<0 ? "Нет ответа" : ms+" мс";
                var content=RouteRow(ServerName(item),item.Protocol+" · "+row.Source,delay);
                var flag=ServerFlag(item.CountryCode ?? item.Name);
                content.Children.Insert(0,new Image { Source=flag,Width=26,Height=20,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,8,0) });
                var button=Button("",()=>{
                    if (busy || vpn.Engaged) return;
                    UpdateVpn(p=>p.Selected=item.Key);
                    render();
                },false,false);
                if (item==selectedNode) button.Style=(Style)Window.FindResource("Tonal");
                var mark=Text("✓",15,Accent);
                mark.VerticalAlignment=VerticalAlignment.Center; mark.Width=18;
                mark.Visibility=item==selectedNode ? Visibility.Visible : Visibility.Hidden;
                content.Children.Insert(0,mark);
                button.Content=content; button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Padding=new Thickness(10,9,10,9); button.Margin=new Thickness(0,0,0,6);
                list.Children.Add(button);
            }
            if (nodes.Length==0) list.Children.Add(Text("Серверы не найдены",14,Muted));
            if (nodes.Length>serverLimit) list.Children.Add(Button("Показать ещё · "+(nodes.Length-serverLimit),()=>{ serverLimit+=100; render(); },false,false));
        }
        int serverLimit=100;
        int LatencyOrder(VpnNode node)
        {
            int value;
            return !latencies.TryGetValue(node.Key,out value) ? Int32.MaxValue-1 : value<0 ? Int32.MaxValue : value;
        }
        async Task MeasureServers(VpnNode[] nodes,Action render)
        {
            var source=latencyCheck=new CancellationTokenSource();
            var token=source.Token;
            render();
            try {
                using (var slots=new SemaphoreSlim(8)) {
                    var groups=nodes.GroupBy(n=>n.Outbound["server"]+"|"+n.Outbound["server_port"]+"|"+n.Outbound["type"]);
                    await Task.WhenAll(groups.Select(async group=>{
                        await slots.WaitAsync(token);
                        try {
                            var node=group.First();
                            int value=await ServerLatency.Measure(node,token);
                            if (token.IsCancellationRequested) return;
                            foreach (var n in group) latencies[n.Key]=value;
                        } finally { slots.Release(); }
                    }));
                }
            } catch (OperationCanceledException) {}
            catch (Exception) { if (!token.IsCancellationRequested) AddLog("Не удалось измерить задержку части серверов."); }
            finally {
                source.Dispose();
                if (source==latencyCheck) { latencyCheck=null; render(); }
            }
        }
    }

    internal static class ServerLatency
    {
        // Only measure the advertised endpoint. Never probe LAN or loopback from a subscription.
        internal static bool Public(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6) address=address.MapToIPv4();
            var b=address.GetAddressBytes();
            if (b.Length==16) return (b[0]&0xe0)==0x20 && !address.IsIPv6Teredo;
            return b[0]!=0 && b[0]!=10 && b[0]!=127 && b[0]<224 && !(b[0]==169 && b[1]==254) &&
                !(b[0]==172 && b[1]>=16 && b[1]<32) && !(b[0]==192 && b[1]==168) && !(b[0]==100 && b[1]>=64 && b[1]<=127);
        }
        internal static async Task<int> Measure(VpnNode node,CancellationToken token)
        {
            try {
                string host=node.Outbound["server"].ToString();
                var lookup=Dns.GetHostAddressesAsync(host);
                if (await Task.WhenAny(lookup,Task.Delay(3000,token))!=lookup) return -1;
                var addresses=(await lookup).Where(Public).OrderBy(a=>a.AddressFamily==AddressFamily.InterNetwork ? 0 : 1);
                string type=node.Outbound["type"].ToString();
                foreach (var address in addresses.Take(2)) {
                    token.ThrowIfCancellationRequested();
                    try {
                        if (type=="tuic" || type=="hysteria2" || type=="hysteria") {
                            using (var ping=new Ping()) {
                                var result=await ping.SendPingAsync(address,2000);
                                if (result.Status==IPStatus.Success) return Math.Max(1,(int)result.RoundtripTime);
                            }
                        } else using (var tcp=new TcpClient(address.AddressFamily)) {
                            var watch=Stopwatch.StartNew();
                            var connect=tcp.ConnectAsync(address,Convert.ToInt32(node.Outbound["server_port"]));
                            if (await Task.WhenAny(connect,Task.Delay(2400,token))==connect) {
                                await connect; return Math.Max(1,(int)watch.ElapsedMilliseconds);
                            }
                        }
                    } catch (SocketException) {} catch (PingException) {}
                }
            } catch (SocketException) {} catch (ArgumentException) {} catch (InvalidOperationException) {}
            return -1;
        }
    }
}
