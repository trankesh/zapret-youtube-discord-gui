using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace ZapretDesktop
{
    internal static class FeatureTests
    {
        static void Check(bool condition, string name) { if (!condition) throw new Exception("FAILED: " + name); }
        static void Throws(Action action, string name) { bool caught = false; try { action(); } catch (InvalidDataException) { caught = true; } catch (IOException) { caught = true; } Check(caught, name); }
        public static string Run(string directory)
        {
            StartupTests.Run();
            ResetTests(directory);
            GuiUpdates.Test();
            InterfaceDns.Test();
            InstallerTests.Run(directory);
            RouteTests(directory);
            VpnTests(directory);
            var interlock=new SweepInterlock();
            Check(!interlock.Active && !interlock.Cancel(),"idle UI is unlocked"); interlock.Begin();
            Check(interlock.Active && interlock.Cancel() && interlock.Active && interlock.Cancelling && !interlock.Cancel(),"cancel is idempotent and UI stays locked until cleanup ends");
            interlock.End(); Check(!interlock.Active && !interlock.Cancelling,"UI unlocked after operation cleanup");
            Check(Shell.FriendlyTarget("YouTubeShort") == "YouTube Short" && Shell.FriendlyTarget("YouTube_Short") == "YouTube Short" && Shell.FriendlyTarget("YouTubeVideoRedirect") == "YouTube Video Redirect" && Shell.FriendlyTarget("DiscordCDN") == "Discord CDN", "target labels preserve brands and abbreviations without extra spaces");
            const string nativeText = "Глобальные параметры TCP\r\nСостояние масштабирования: normal\r\n";
            Check(NativeOutput.Decode(Encoding.UTF8.GetBytes(nativeText), 866) == nativeText, "UTF-8 native tool output preserves Cyrillic");
            Check(NativeOutput.Decode(Encoding.GetEncoding(866).GetBytes(nativeText), 866) == nativeText, "OEM native tool output preserves Cyrillic");
            Check(NativeOutput.Decode(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(nativeText)).ToArray(), 866) == nativeText, "Unicode native tool output preserves Cyrillic");
            string dnsPath=Path.Combine(directory,"dns-hosts");
            File.WriteAllText(dnsPath,"127.0.0.1 localhost\n10.0.0.1 dns.google private.lan # keep alias\n");
            string dnsRemote="203.0.113.1 example.org\n203.0.113.2 dns.google another.example\n";
            string dnsSource=SecureDns.HostsSource(dnsRemote,true);
            Check(dnsSource.Contains("203.0.113.2 another.example") && !dnsSource.Contains("203.0.113.2 dns.google"),"DNS endpoint overrides conflicting remote mapping, preserves unrelated alias");
            var dnsPlan=HostsUpdate.Plan(dnsPath,dnsSource);
            Check(dnsPlan.Text.Contains("10.0.0.1\tprivate.lan # keep alias") && dnsPlan.Text.Contains("2620:119:fc::2 doh.opendns.com"),"DNS hosts preserves unrelated local aliases and includes OpenDNS IPv6");
            HostsUpdate.Apply(dnsPlan,Path.Combine(directory,"dns-backups"));
            Check(HostsUpdate.Plan(dnsPath,dnsSource).Current,"DNS hosts merge is idempotent");
            var dnsOff=HostsUpdate.Plan(dnsPath,SecureDns.HostsSource(dnsRemote,false));
            Check(!dnsOff.Current && dnsOff.Removed>0,"DNS hosts opt-out detects removal from managed block");
            HostsUpdate.Apply(dnsOff,Path.Combine(directory,"dns-backups"));
            Check(!File.ReadAllText(dnsPath).Contains("dns.quad9.net") && File.ReadAllText(dnsPath).Contains("private.lan"),"DNS hosts opt-out preserves unrelated mappings");
            foreach (var provider in SecureDns.Providers) {
                Check(provider.V4.Concat(provider.V6).All(ip=>System.Net.IPAddress.Parse(ip)!=null) && new Uri(provider.Template).Scheme=="https","DNS catalog contains valid IPs and HTTPS templates");
                string script=SecureDns.Script("Apply","11111111-1111-1111-1111-111111111111",provider,"C:\\backup user's\\dns.xml");
                Check(script.Contains("backup user''s") && script.Contains("Add-Type -TypeDefinition") && !script.Contains("Assembly]::LoadFrom"),"DNS quotes paths and embeds native helper without loading writable executables");
            }
            string path = Path.Combine(directory, "hosts"); string backups = Path.Combine(directory, "backups");
            string original = "# Личные записи\r\n127.0.0.1 localhost\r\n10.0.0.1 github.com private.lan # keep comment\r\n192.168.1.20 printer.lan\r\n";
            byte[] bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(original)).ToArray(); File.WriteAllBytes(path, bytes);
            string remote = "140.82.121.3 github.com\n146.75.22.132 objects.githubusercontent.com\n";
            var plan = HostsUpdate.Plan(path, remote);
            Check(!plan.Current && plan.Added == 1 && plan.Changed == 1, "hosts added/changed counts");
            Check(plan.Text.Contains("10.0.0.1\tprivate.lan # keep comment") && plan.Text.Contains("192.168.1.20 printer.lan") && plan.Text.Contains("# Личные записи"), "hosts preserves aliases, comments, unrelated entries and Cyrillic");
            var receipt = HostsUpdate.Apply(plan, backups); Check(File.ReadAllBytes(receipt.Backup).SequenceEqual(bytes), "hosts exact backup");
            Check(File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[] { 239, 187, 191 }), "hosts BOM preservation");
            Check(HostsUpdate.Plan(path, remote).Current, "hosts semantic current and idempotence");
            Check(HostsUpdate.Apply(HostsUpdate.Plan(path, remote), backups) == null, "hosts no rewrite when current");
            HostsUpdate.Restore(path, receipt, backups); Check(File.ReadAllBytes(path).SequenceEqual(bytes), "hosts exact restore");
            plan = HostsUpdate.Plan(path, remote); File.AppendAllText(path, "# later edit\r\n");
            Throws(() => HostsUpdate.Apply(plan, backups), "hosts stale preview refusal");
            Check(File.ReadAllText(path).Contains("later edit"), "hosts stale edit not lost");
            plan = HostsUpdate.Plan(path, remote); receipt = HostsUpdate.Apply(plan, backups); File.AppendAllText(path, "# another application\r\n");
            Throws(() => HostsUpdate.Restore(path, receipt, backups), "hosts refuses restore over subsequent edits");
            Throws(() => HostsUpdate.Plan(path, "<html>Error</html>"), "hosts rejects HTML");
            File.WriteAllText(path, "# BEGIN Zapret Desktop (Flowseal)\n");
            Throws(() => HostsUpdate.Plan(path, remote), "hosts rejects malformed managed block");
            File.WriteAllText(path, "140.82.121.3 github.com\n146.75.22.132 objects.githubusercontent.com\n127.0.0.1 localhost\n");
            Check(HostsUpdate.Plan(path, remote).Current, "recognizes original/manual Flowseal hosts without rewriting");
            File.WriteAllText(path, "# BEGIN Zapret Desktop (Flowseal)\n1.1.1.1 github.com\n# END Zapret Desktop (Flowseal)\n127.0.0.1 localhost\n");
            plan = HostsUpdate.Plan(path, remote); HostsUpdate.Apply(plan, backups);
            Check(File.ReadAllText(path).Split(new[] { "# BEGIN Zapret Desktop" }, StringSplitOptions.None).Length == 2, "managed block replaced once");
            var settings = new JavaScriptSerializer().Deserialize<Settings>("{}"); Check(settings.CloseToTray && settings.SetupVersion == 0, "tray defaults and setup migration");
            string bundle = EmbeddedBundle.Extract(Path.Combine(directory, "bundled")); Check(Bundle.Valid(bundle) && Bundle.Version(bundle) == EmbeddedBundle.Version, "embedded official bundle extraction"); Bundle.ValidateForSetup(bundle);
            var allStrategies = Bundle.Strategies(bundle);
            var general = allStrategies.First(s => s.Name == "general");
            var game = GameFilter.Read(bundle);
            string originalArgs = Bundle.Arguments(general,bundle,game);
            Check(originalArgs.Contains("list-general-user.txt") && originalArgs.Contains("list-exclude-user.txt"),
                "Flowseal receives the two user files edited by Routes");
            Check(originalArgs.Contains("list-general-services.txt") && originalArgs.Contains("list-exclude-services.txt"),
                "Flowseal also receives service lists independently of personal lists");
            string registry=RegistryRoutes.Cache(bundle);
            Bundle.WriteBackup(registry,"blocked.example\n");
            Check(Bundle.Arguments(general,bundle,game)==originalArgs,"downloading a registry leaves it disabled");
            RegistryRoutes.SetEnabled(bundle,true);
            foreach (var strategy in allStrategies) {
                string vanilla=Bundle.RawArguments(strategy,bundle,game);
                string extended=Bundle.Arguments(strategy,bundle,game);
                Check(extended.Contains(registry),"v2 registry routes available for "+strategy.Name);
                Check(extended.Contains("list-general-services.txt") && extended.Contains("list-exclude-services.txt"),"service lists and registry coexist for "+strategy.Name);
                var sections=System.Text.RegularExpressions.Regex.Split(extended,@"\s+--new(?=\s|$)");
                Check(sections.Where(part=>part.Contains(registry)).All(part=>part.Contains("list-general-user.txt") &&
                    (part.Contains("list-exclude-user.txt") || part.Contains("--import=h"))),"user exceptions guard every registry profile");
                Check(sections.Where(part=>part.Contains("--hostlist=") || part.Contains("--hostlist-domains="))
                    .All(part=>part.Contains("--import=h") || part.Contains("list-exclude-services.txt") && part.Contains("list-exclude-user.txt")),
                    "dedicated domains also respect direct rules");
                if (vanilla.Contains("--template=h"))
                    Check(sections.Where(part=>part.Contains("--import=h")).All(part=>!part.Contains("list-exclude-user.txt") &&
                        !part.Contains("list-exclude-services.txt")),"inherited exclusions not duplicated");
            }
            string userHostlist="--hostlist="+Engine.Quote(Path.Combine(bundle,"lists","list-general-user.txt"));
            string legacy=userHostlist+" --new --filter-tcp=443";
            string legacyExpanded=RegistryRoutes.Apply(bundle,legacy);
            Check(legacyExpanded.Contains("list-exclude-user.txt") && legacyExpanded.Contains(registry) &&
                legacyExpanded.EndsWith(" --new --filter-tcp=443",StringComparison.Ordinal),"non-template profiles get explicit personal override, unrelated profiles are unchanged");
            RegistryRoutes.SetEnabled(bundle,false);
            Check(Bundle.Arguments(general,bundle,game)==originalArgs,"registry switch restores original arguments");
            const string slot = "ACTIVE_DISCORD";
            StrategyFakes.Set(general,bundle,slot,"stun2.bin");
            string updatedArgs = Bundle.Arguments(general,bundle,game);
            Check(updatedArgs.Contains("--blob=zapret_gui_override_ACTIVE_DISCORD:@") && updatedArgs.Contains(":blob=zapret_gui_override_ACTIVE_DISCORD:") && !updatedArgs.Contains(":blob=ACTIVE_DISCORD:"),"selected fake applies to all matching Lua parameters");
            StrategyFakes.Set(general,bundle,slot,null);
            Check(Bundle.Arguments(general,bundle,game)==originalArgs,"restoring the default fake restores the original command");
            Check(Flowseal2.YoutubeMode(bundle)=="ws-disorder","upstream YouTube default");
            foreach (string mode in Flowseal2.YoutubeModes) {
                Flowseal2.SaveYoutubeMode(bundle,mode);
                foreach (var strategy in allStrategies) {
                    string args=Bundle.Arguments(strategy,bundle,game);
                    Check(args.StartsWith("--chdir ") && args.Contains("--lua-init=@") &&
                        args.Contains("--name=GooglevideoWS")== (mode!="disabled") &&
                        args.Contains("--blob=gz:0x00000000")== (mode=="ws-fake"),"v2 arguments "+mode+" / "+strategy.Name);
                }
            }
            Flowseal2.SaveYoutubeMode(bundle,"ws-disorder");
            Check(allStrategies.Count==24 && allStrategies.Any(s=>s.Name=="general (ALT14)"),"all official Flowseal 2.0.0 strategies");
            var alt14=allStrategies.Single(s=>s.Name=="general (ALT14)");
            StrategyFakes.Set(alt14,bundle,"quic_google2","quic_initial_www_google_com_3.bin");
            string quicArgs=Bundle.Arguments(alt14,bundle,new GameFilter { Mode="udp", Udp="1024-2048" });
            Check(quicArgs.Contains("--wf-udp-out=443,19294-19344,50000-50100,1024-2048") &&
                quicArgs.Contains("--filter-udp=1024-2048") && quicArgs.Contains(":blob=zapret_gui_override_quic_google2:") &&
                quicArgs.Contains(":blob=quic_google3:") && !quicArgs.Contains(":blob=quic_google2:"),"QUIC aliases and v2 game filter coexist");
            const string discordPacket="ACTIVE_DISCORD_UDP.bin";
            var oldPacket=File.ReadAllBytes(Path.Combine(bundle,"bin",discordPacket));
            StrategyFakes.SetActive(bundle,discordPacket,"stun2.bin");
            Check(StrategyFakes.CurrentActive(bundle,discordPacket,new[]{"stun2.bin"})=="stun2.bin" &&
                File.ReadAllBytes(Path.Combine(bundle,"bin",discordPacket+".ui-backup")).SequenceEqual(oldPacket),"global fake replacement with rollback copy");
            Check(Bundle.RuntimeProblem(bundle)==null,"complete Flowseal bundle available");
            string ipMode=Bundle.IpMode(bundle); Bundle.SetIpMode(bundle,"none"); Bundle.ValidateForSetup(bundle); Bundle.SetIpMode(bundle,ipMode);
            string missingFixture=Bundle.EnginePath(bundle); var engineFixture=File.ReadAllBytes(missingFixture); File.Delete(missingFixture);
            Check(Bundle.RuntimeProblem(bundle)!=null,"removed engine requires bundle selection"); File.WriteAllBytes(missingFixture,engineFixture);
            Check(Bundle.RuntimeProblem(Path.Combine(directory,"deleted-flowseal"))!=null && Bundle.RuntimeProblem("")!=null,"missing folder and empty selection are blocked");
            Check(Bundle.TestSubset(allStrategies, new[] { allStrategies[1].Name.ToUpperInvariant(), "missing" }, true).Single().Name == allStrategies[1].Name, "selected test scope is exact and case-insensitive");
            Check(Bundle.TestSubset(allStrategies, new string[0], true).Count == 0 && Bundle.TestSubset(allStrategies, new string[0], false).Count == allStrategies.Count, "empty selection never becomes all strategies");
            string serviceFile = Path.Combine(bundle, "service.bat"), originalService = File.ReadAllText(serviceFile);
            File.WriteAllText(serviceFile, "@echo off\r\nset \"LOCAL_VERSION=9.8.7\"\r\n"); Check(Bundle.Version(bundle) == "9.8.7", "bundle version reads installed service data");
            File.WriteAllText(serviceFile, originalService);
            Check(GestureMath.Commit(44,1000) && GestureMath.Commit(18,100) && !GestureMath.Commit(18,300) && !GestureMath.Commit(-50,100), "drag completion thresholds and reversed gesture");
            Check(GestureMath.Pull(30,80) == 0 && GestureMath.Pull(130,80) == 50, "sheet pull starts only after reaching list top");
            settings.TestSelectedOnly = true; settings.TestStrategies = new[] { allStrategies[1].Name };
            var roundtrip = new JavaScriptSerializer().Deserialize<Settings>(new JavaScriptSerializer().Serialize(settings)); Check(roundtrip.TestSelectedOnly && roundtrip.TestStrategies.Single() == allStrategies[1].Name, "test scope settings persist");
            foreach (var strategy in Bundle.Strategies(bundle)) Bundle.Arguments(strategy, bundle, new GameFilter());
            string userList = Path.Combine(bundle, "lists", "list-general-user.txt"); File.WriteAllText(userList, "custom.example\n");
            Check(EmbeddedBundle.Extract(Path.Combine(directory, "bundled")) == bundle && File.ReadAllText(userList) == "custom.example\n", "embedded bundle reuse preserves user edits");
            File.Delete(Path.Combine(bundle,"lists","list-google.txt"));
            string repaired=EmbeddedBundle.Extract(Path.Combine(directory,"bundled"));
            Check(repaired!=bundle && Bundle.UsableForSetup(repaired) && File.ReadAllText(userList)=="custom.example\n",
                "quick start skips an incomplete bundle and leaves original user files in place");
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BundledZapret.zip")) using (var memory = new MemoryStream()) {
                stream.CopyTo(memory); Check(HostsUpdate.Hash(memory.ToArray()) == "D684DD566FF286A4C4FC5615E06455058859F01E98142E2853468A9509AC3D70", "embedded bundle provenance hash");
            }
            using (var memory = new MemoryStream()) {
                using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true)) using (var writer = new StreamWriter(archive.CreateEntry("../escaped.txt").Open())) writer.Write("bad");
                memory.Position = 0; string extract = Path.Combine(directory, "bad-zip"); Directory.CreateDirectory(extract);
                using (var archive = new ZipArchive(memory, ZipArchiveMode.Read)) Throws(() => EmbeddedBundle.ExtractSafe(archive, extract), "ZIP traversal refusal");
                Check(!File.Exists(Path.Combine(directory, "escaped.txt")), "ZIP cannot escape destination");
            }
            using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location)) Check(icon != null && icon.Width >= 16, "native executable icon");
            return "PASS three login modes, partial failures and cancellation, startup XML, ACL and fake scheduler, hosts safeguards, bundle recovery, strategies, ZIP guards, tray defaults and icon";
        }
        static void ResetTests(string directory)
        {
            string data=Path.Combine(directory,"reset-fixture"),external=Path.Combine(data,"external");
            Directory.CreateDirectory(external);
            string externalList=Path.Combine(external,"list-general-user.txt");
            File.WriteAllText(externalList,"keep.example");
            var old=new Settings { Root=external,SetupVersion=1,ConnectionMode="Both",Strategy="custom",
                AdvancedMode=true,CloseToTray=false,IncludeDnsHosts=false,DnsBackup="recovery.xml",DnsProviderId="old",AccentColor="#ABCDEF" };
            string prefs=Path.Combine(data,"settings.json"),vpn=Path.Combine(data,"vpn.dat");
            var json=new JavaScriptSerializer();
            string previous=json.Serialize(old);
            File.WriteAllText(prefs,previous); File.WriteAllText(vpn,"encrypted-fixture");
            Throws(()=>ProfileReset.Commit(data,old,()=>{throw new IOException("fake scheduler error");}),"failed reset is reported");
            Check(File.ReadAllText(prefs)==previous && File.ReadAllText(vpn)=="encrypted-fixture","settings and VPN restored after failed reset");
            bool disabled=false;
            var clean=ProfileReset.Commit(data,old,()=>disabled=true);
            var saved=json.Deserialize<Settings>(File.ReadAllText(prefs));
            Check(disabled && String.IsNullOrEmpty(saved.Root) && saved.SetupVersion==0 && saved.ConnectionMode==null &&
                saved.Strategy==null && !saved.AdvancedMode && saved.CloseToTray && saved.IncludeDnsHosts && saved.AccentColor==AccentTheme.Default &&
                saved.DnsBackup=="recovery.xml" && saved.DnsProviderId==null && saved.BundleProfile==clean.BundleProfile,"restore defaults and retain recovery references");
            string backup=Path.Combine(data,"backups","reset-"+clean.BundleProfile);
            Check(File.ReadAllText(Path.Combine(backup,"settings.json"))==previous && File.ReadAllText(Path.Combine(backup,"vpn.dat"))=="encrypted-fixture" &&
                !File.Exists(vpn) && File.ReadAllText(externalList)=="keep.example","isolate old profile and preserve external files");
            var oldRoot=EmbeddedBundle.Extract(data);
            var routes=new DomainRoutes(oldRoot);
            routes.SetService(new[]{"example.org"},RouteMode.Vpn); routes.Save();
            string next=EmbeddedBundle.Extract(data,saved.BundleProfile);
            Check(oldRoot!=next && !new DomainRoutes(next).Configured.Contains("example.org") &&
                new DomainRoutes(oldRoot).Mode("example.org")==RouteMode.Vpn && EmbeddedBundle.Extract(data,clean.BundleProfile)==next,"fresh embedded defaults persist without touching old routes");
        }
        static string VpnLinks()
        {
            return "vless://c4db71d2-8d3c-4cfd-aef4-3c33d96bc8af@edge.example:443?security=tls&type=ws&path=%2Fws&host=edge.example&alpn=http%2F1.1#First\n"+
                "vless://c4db71d2-8d3c-4cfd-aef4-3c33d96bc8af@edge.example:443?security=reality&flow=xtls-rprx-vision&pbk=HhEBLCN3X9aA0Dkf73rA6g6J0SQHNdRNPk7HFfNMSWg&sid=abcd&fp=chrome&sni=edge.example#Reality\n"+
                "trojan://demo%40key@server.example:443?sni=server.example#Second\n"+
                "hy2://pass@server.example:443#Hy2\n"+
                "ss://"+Convert.ToBase64String(Encoding.UTF8.GetBytes("aes-128-gcm:demo"))+"@server.example:8443#SS\n"+
                "tuic://c4db71d2-8d3c-4cfd-aef4-3c33d96bc8af:demo@server.example:443#TUIC\n"+
                "anytls://demo@server.example:443#AnyTLS\n"+
                "vmess://"+Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"add\":\"server.example\",\"id\":\"c4db71d2-8d3c-4cfd-aef4-3c33d96bc8af\",\"port\":443,\"tls\":\"tls\",\"net\":\"ws\"}"))+
                "\nunsupported://unknown";
        }

        static void VpnTests(string directory)
        {
            VpnFirewall.VerifyLayout();
            VpnCore.VerifyBundle();
            Check(Shell.Country("🇳🇱 Amsterdam")=="NL" && Shell.Country("DE-1")=="DE","country flags from profile name");
            Check(!ServerLatency.Public(System.Net.IPAddress.Loopback) && !ServerLatency.Public(System.Net.IPAddress.Parse("192.168.1.1")),"latency ignores private addresses");
            var yaml=VpnImport.Parse("proxies:\n  - {name: Test, type: trojan, server: edge.example, port: 443, password: test}\n  - name: Node\n    type: ss\n    server: ss.example\n    port: 8080\n    cipher: aes-128-gcm\n    password: secret","fixture",null);
            Check(yaml.Nodes.Count==2,"Clash YAML flow and block syntax");
            var extra=VpnImport.Parse("http://user:password@edge.example:8080#Example\nsocks5://test:secret@edge.example:1080?country=NL#Amsterdam","fixture",null);
            Check(extra.Nodes.Count==2 && extra.Nodes[1].CountryCode=="NL","HTTP SOCKS and country field");
            Throws(()=>VpnImport.Parse("proxies: [*untrusted]","",null),"reject YAML aliases");
            var xnode=VpnImport.Parse("vless://c4db71d2-8d3c-4cfd-aef4-3c33d96bc8af@edge.example:443?security=tls&type=xhttp&path=%2Fx&mode=packet-up&host=edge.example#X","demo",null).Nodes.Single();
            Check(xnode.Xhttp && VpnImport.XrayConfig(xnode,12345,"secret").Contains("packet-up"),"XHTTP URI");
            string root=Path.Combine(directory,"vpn-tests");
            Directory.CreateDirectory(Path.Combine(root,"lists"));
            var draft=new DomainRoutes(root);
            draft.Set(new[]{"example.org","before.example"},RouteMode.Zapret);
            draft.Save();
            draft=new DomainRoutes(root);
            draft.Set(new[]{"example.org","other.example"},RouteMode.Vpn);
            draft.Set(new[]{"direct.example.org"},RouteMode.Exclude);
            draft.Save();
            var routes=new DomainRoutes(root);
            routes.SetService(new[]{"service.example"},RouteMode.Vpn);
            routes.Save();
            routes=new DomainRoutes(root);
            Check(routes.Mode("example.org")==RouteMode.Vpn && !File.ReadAllText(Path.Combine(root,"lists","list-general-user.txt")).Contains("example.org") &&
                File.ReadAllLines(Path.Combine(root,"lists","list-exclude-user.txt")).Contains("example.org"),"VPN overrides Zapret inclusion");
            routes.Set(new[]{"other.example"},RouteMode.Zapret); routes.Save();
            routes=new DomainRoutes(root);
            Check(routes.Mode("other.example")==RouteMode.Zapret,"switch VPN back to Zapret");
            string links=VpnLinks();
            var sub=VpnImport.Parse(Convert.ToBase64String(Encoding.UTF8.GetBytes(links)),"Test","https://subscription.example/private-token");
            Check(sub.Nodes.Count==8 && sub.Skipped==1,"server URI protocols and Base64 list");
            var profiles=new VpnProfiles(); profiles.Replace(null,sub); profiles.Selected=sub.Nodes[0].Key;
            profiles.Save(root);
            var file=File.ReadAllText(Path.Combine(root,"vpn.dat"));
            Check(!file.Contains("private-token") && !file.Contains("edge.example"),"no plaintext profile");
            var saved=VpnProfiles.Load(root);
            Check(saved.Current.Name=="First","encrypted profile round trip");
            var json=VpnConfiguration.Build(saved.Current,routes,false);
            Check(json.Contains("service.example") && !routes.Personal.Contains("service.example"),"VPN consumes service rules without copying to personal");
            Check(json.Contains("/ws") && json.Contains("http/1.1") && json.Contains("hijack-dns") && json.IndexOf("direct.example.org")<json.IndexOf("\"example.org\"") &&
                json.Contains("\"final\":\"direct\"") && json.Contains("\"outbound\":\"vpn\""),"split routes and precedence");
            Check(VpnConfiguration.Build(saved.Current,routes,true).Contains("\"final\":\"vpn\""),"full mode");
            var updated=VpnImport.Parse(links.Replace("demo%40key","newsecret"),"Test",sub.Url);
            saved.Replace(saved.Sources[0],updated);
            Check(saved.Current.Name=="First","retain selection after refresh");
            saved.Replace(updated,null);
            Check(saved.Current==null && saved.Selected==null,"remove selected source");
            var xray=VpnImport.Parse("[{\"remarks\":\"Example\",\"outbounds\":[{\"protocol\":\"trojan\",\"settings\":{\"servers\":[{\"address\":\"example.org\",\"port\":443,\"password\":\"test\"}]},\"streamSettings\":{\"network\":\"ws\",\"security\":\"tls\",\"tlsSettings\":{\"serverName\":\"demo.example\"},\"wsSettings\":{\"path\":\"/socket\"}}}]}]","Test",null);
            Check(xray.Nodes[0].Name=="Example" && VpnConfiguration.Build(xray.Nodes[0],routes,false).Contains("/socket"),"import Xray stream settings");
            var raw=VpnImport.Parse("{\"inbounds\":[{\"type\":\"mixed\"}],\"outbounds\":[{\"type\":\"trojan\",\"password\":\"secret\",\"server\":\"demo.example\",\"server_port\":443,\"bind_interface\":\"untrusted\",\"tls\":{\"enabled\":true}}]}","Test",null);
            Check(!VpnConfiguration.Build(raw.Nodes[0],routes,false).Contains("untrusted"),"ignore provider system fields");
            Throws(()=>VpnImport.Parse("https://unsupported","",null),"unsupported source");
            Throws(()=>VpnImport.Parse("trojan://demo@server.example:443?insecure=1","",null),"insecure URI");
            Throws(()=>VpnImport.Parse("{\"type\":\"trojan\",\"password\":\"secret\",\"server\":\"demo.example\",\"server_port\":443,\"tls\":{\"certificate_path\":\"local\"}}","",null),"reject local certificate path");
        }

        static void RouteTests(string directory)
        {
            string root=Path.Combine(directory,"routes");
            string lists=Path.Combine(root,"lists"); Directory.CreateDirectory(lists);
            string include=Path.Combine(lists,"list-general-user.txt"), exclude=Path.Combine(lists,"list-exclude-user.txt");
            string original="# keep comment\r\nkeep.example\r\nmove.example\r\n";
            File.WriteAllText(include,original);
            File.WriteAllText(exclude,"old.example\r\n");
            var draft=new DomainRoutes(root);
            draft.Set(new[]{"move.example"},RouteMode.Exclude);
            draft.Set(new[]{"new.example"},RouteMode.Zapret);
            Check(draft.Dirty && draft.Mode("move.example")==RouteMode.Exclude && File.ReadAllText(include)==original,"route edits are staged");
            draft.Save();
            var saved=new DomainRoutes(root);
            Check(File.ReadAllText(include).Contains("# keep comment") && saved.Mode("keep.example")==RouteMode.Zapret &&
                saved.Mode("new.example")==RouteMode.Zapret && saved.Mode("move.example")==RouteMode.Exclude &&
                !File.ReadAllText(include).Contains("move.example") && File.ReadAllText(include+".ui-backup")==original,"move between Flowseal lists and backup");
            saved.Set(new[]{"new.example"},RouteMode.Default);
            File.AppendAllText(exclude,"external.example\r\n");
            Throws(saved.Save,"stale edits protect external file changes");
            Check(new DomainRoutes(root).Mode("new.example")==RouteMode.Zapret &&
                DomainRoutes.Normalize("https://ПРИМЕР.РФ/page")=="xn--e1afmkfd.xn--p1ai" &&
                DomainRoutes.Normalize("127.0.0.1")==null,"validate domains and preserve external edits");
            var catalog=RouteCatalog.All;
            Check(catalog.Length>=220 && catalog.Select(p=>p.Name).Distinct().Count()==catalog.Length,"unique service names");
            Check(catalog.Select(p=>p.Category).Distinct().Count()==9,"service categories");
            Check(catalog.All(p=>p.Domains.Length>0 && p.Domains.All(d=>DomainRoutes.Normalize(d)==d)),"preset validation");
            var allDomains=catalog.SelectMany(p=>p.Domains).ToArray();
            Check(allDomains.Distinct().Count()==allDomains.Length,"no domains shared between groups");
            var claude=RouteCatalog.Filter(null,"Anthropic").Single();
            Check(claude.Name=="Claude" && claude.Domains.Contains("claude.ai") && claude.Domains.Contains("claudeusercontent.com"),"Claude and files");
            Check(RouteCatalog.Filter(null,"https://api.openai.com/v1").Single().Name=="ChatGPT" &&
                RouteCatalog.Filter(null,"клод").Single()==claude && !RouteCatalog.Filter("Видео и стримы","клод").Any(),"preset search by domain or alias");
            Check(RouteCatalog.Filter(null,"YouTube").First().Domains.Contains("googlevideo.com"),"YouTube media");
            var apply=new DomainRoutes(root);
            string beforeInclude=File.ReadAllText(include),beforeExclude=File.ReadAllText(exclude);
            apply.SetService(claude.Domains,RouteMode.Vpn); apply.Save();
            var restored=new DomainRoutes(root);
            Check(claude.Domains.All(d=>restored.Mode(d)==RouteMode.Vpn) && restored.Mode("chatgpt.com")==RouteMode.Default,"isolated service rules");
            Check(!restored.Personal.Intersect(claude.Domains).Any() && File.ReadAllText(include)==beforeInclude &&
                File.ReadAllText(exclude)==beforeExclude && !File.Exists(Path.Combine(lists,"list-vpn-user.txt")),"service edit leaves all personal files untouched");
            string serviceInclude=Path.Combine(lists,"list-general-services.txt"), serviceExclude=Path.Combine(lists,"list-exclude-services.txt");
            Check(File.ReadAllLines(serviceExclude).Contains("claude.ai"),"VPN service bypasses host filters");
            var one=new[]{"claude.ai"};
            restored.Set(one,RouteMode.Zapret); restored.Save();
            restored=new DomainRoutes(root);
            Check(restored.Personal.Contains("claude.ai") && restored.Mode("claude.ai")==RouteMode.Zapret &&
                restored.ServiceMode("claude.ai")==RouteMode.Vpn && !File.ReadAllLines(serviceExclude).Contains("claude.ai"),"personal rule overrides service");
            restored.SetService(claude.Domains,RouteMode.Exclude); restored.Save();
            restored=new DomainRoutes(root);
            Check(restored.Mode("claude.ai")==RouteMode.Zapret && restored.Mode("anthropic.com")==RouteMode.Exclude,"group edits preserve manual overrides");
            restored.Set(one,RouteMode.Default); restored.Save();
            restored=new DomainRoutes(root);
            Check(restored.Mode("claude.ai")==RouteMode.Exclude && File.ReadAllLines(serviceExclude).Contains("claude.ai"),"remove personal rule restores service");
            restored.SetService(one,RouteMode.Zapret); restored.Save();
            restored=new DomainRoutes(root);
            Check(!restored.Personal.Contains("claude.ai") && restored.Mode("claude.ai")==RouteMode.Zapret &&
                File.ReadAllLines(serviceInclude).Contains("claude.ai") && restored.Mode("anthropic.com")==RouteMode.Exclude,"individual service edits stay separate from personal domains");
            var stale=new DomainRoutes(root);
            restored.SetService(claude.Domains,RouteMode.Default); restored.Save();
            stale.SetService(one,RouteMode.Vpn);
            Throws(stale.Save,"protect concurrent service edits");
            restored=new DomainRoutes(root);
            Check(!restored.Services.Any() && !File.ReadAllText(serviceInclude).Contains("claude.ai"),"reset service rules");
            var hosts=Path.Combine(lists,"list-general.txt");
            File.WriteAllText(hosts,"example.net\nchatgpt.com\n");
            string args="--hostlist="+Engine.Quote(hosts)+" --hostlist-exclude-domains=except.example.net --hostlist-domains=video.example";
            var split=new RoutePlan(root,args,true,true,false);
            var full=new RoutePlan(root,args,true,true,true);
            var vpnOnly=new RoutePlan(root,null,false,true,false);
            var zapretOnly=new RoutePlan(root,args,true,false,false);
            Check(split.Resolve(restored,"api.chatgpt.com")==RouteMode.Zapret && split.Resolve(restored,"video.example")==RouteMode.Zapret &&
                split.Resolve(restored,"except.example.net")==RouteMode.Exclude && split.Resolve(restored,"claude.ai")==RouteMode.Exclude &&
                full.Resolve(restored,"chatgpt.com")==RouteMode.Vpn && vpnOnly.Resolve(restored,"chatgpt.com")==RouteMode.Exclude,"automatic route badges by mode and suffix");
            restored.SetService(one,RouteMode.Vpn);
            restored.Set(new[]{"account.claude.ai"},RouteMode.Exclude);
            Check(split.Resolve(restored,"api.claude.ai")==RouteMode.Vpn && full.Resolve(restored,"account.claude.ai")==RouteMode.Exclude &&
                zapretOnly.Resolve(restored,"claude.ai")==RouteMode.Exclude && vpnOnly.Resolve(restored,"keep.example")==RouteMode.Exclude,"inactive engines and personal subdomain exception");
            var token=System.Threading.CancellationToken.None;
            string feed=String.Join("\n",Enumerable.Range(1,1000).Select(n=>"r"+n+".example"));
            Check(RegistryRoutes.ParseFeed(feed+"\nr1.example\n",token).Length==1000,"normalize and deduplicate registry");
            Throws(()=>RegistryRoutes.ParseFeed("<html>Unavailable</html>",token),"reject non-domain responses");
        }
    }
}
