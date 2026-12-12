using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace ZapretDesktop
{
    internal sealed class VpnNode
    {
        public string Name { get; set; }
        public string Key { get; set; }
        public string CountryCode { get; set; }
        public Map Outbound { get; set; }
        internal bool Bridge;
        internal string Endpoint;
        internal string HelperPath;
        internal bool Xhttp { get { object value; return Outbound.TryGetValue("transport",out value) && ((Map)value)["type"].ToString()=="xhttp"; } }
        internal string Protocol { get { return Outbound["type"].ToString().ToUpperInvariant()+(Xhttp ? " · XHTTP" : ""); } }
    }

    internal sealed class VpnSubscription
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public string Updated { get; set; }
        public string Usage { get; set; }
        public int RefreshHours { get; set; }
        public string Announcement { get; set; }
        public int Skipped { get; set; }
        public List<VpnNode> Nodes { get; set; }
    }

    internal sealed class VpnProfiles
    {
        public List<VpnSubscription> Sources { get; set; }
        public string Selected { get; set; }
        public bool AllTraffic { get; set; }
        public bool KillSwitch { get; set; }
        public VpnProfiles() { Sources=new List<VpnSubscription>(); }
        internal VpnNode Current { get { return Sources.SelectMany(s=>s.Nodes).FirstOrDefault(n=>n.Key==Selected); } }
        internal static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength=8388608, RecursionLimit=24 }; } }
        internal static VpnProfiles Load(string folder)
        {
            string path=Path.Combine(folder,"vpn.dat");
            if (!File.Exists(path)) return new VpnProfiles();
            try {
                byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
                try { return Json.Deserialize<VpnProfiles>(Encoding.UTF8.GetString(plain)); }
                finally { Array.Clear(plain,0,plain.Length); }
            } catch { throw new InvalidDataException("Не удалось открыть VPN-профиль. Войди в ту учётную запись Windows, где добавлял подписки."); }
        }
        internal void Save(string folder)
        {
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"vpn.dat"), temp=path+"."+Guid.NewGuid().ToString("N");
            byte[] plain=Encoding.UTF8.GetBytes(Json.Serialize(this));
            try {
                File.WriteAllBytes(temp,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));
                if (File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
            } finally { Array.Clear(plain,0,plain.Length); if (File.Exists(temp)) File.Delete(temp); }
        }
        internal void Replace(VpnSubscription previous,VpnSubscription next)
        {
            if (previous!=null) Sources.Remove(previous);
            if (next!=null) Sources.Add(next);
            if (Current==null) Selected=null;
        }
    }

    internal static partial class VpnImport
    {
        const int Limit=2097152;
        static readonly string[] Types={"vless","vmess","shadowsocks","trojan","hysteria2","tuic","anytls","socks","http"};
        static string Get(Map obj,string key,string fallback="")
        {
            object v;
            return obj.TryGetValue(key,out v) && v!=null ? v.ToString() : fallback;
        }
        static string Decode(string text)
        {
            text=text.Trim().Replace('-','+').Replace('_','/');
            return new UTF8Encoding(false,true).GetString(Convert.FromBase64String(text.PadRight((text.Length+3)/4*4,'=')));
        }
        static string Clean(string name)
        {
            return new string(name.Where(c=>!Char.IsControl(c) && Char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format).Take(90).ToArray()).Trim();
        }
        static string Field(string value)
        {
            if (value.StartsWith("base64:",StringComparison.OrdinalIgnoreCase)) {
                try { return Clean(Decode(value.Substring(7))); } catch { return ""; }
            }
            return Clean(value);
        }
        static string Stats(string value)
        {
            long used=0,total=0,expiry=0;
            foreach (string part in value.Split(';')) {
                var kv=part.Trim().Split('=');
                long n;
                if (kv.Length!=2 || !Int64.TryParse(kv[1],out n) || n<0) continue;
                if (kv[0]=="total") total=n;
                if (kv[0]=="download" || kv[0]=="upload") used+=n;
                if (kv[0]=="expire") expiry=n;
            }
            var parts=new List<string>();
            if (total>0) parts.Add((used/1073741824d).ToString("0.#")+" из "+(total/1073741824d).ToString("0.#")+" ГБ");
            if (expiry>0 && expiry<253402300800L) parts.Add("до "+new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(expiry).ToLocalTime().ToString("dd.MM.yyyy"));
            return String.Join(" · ",parts);
        }
        internal static async Task<VpnSubscription> Read(string input,string name,CancellationToken token)
        {
            input=input.Trim(); name=Clean(name);
            if (!input.StartsWith("https://",StringComparison.OrdinalIgnoreCase))
                return await Task.Run(()=>Parse(input,name,null),token);
            Uri uri;
            if (input.Any(Char.IsWhiteSpace) || !Uri.TryCreate(input,UriKind.Absolute,out uri) || uri.IsLoopback || uri.UserInfo.Length!=0)
                throw new InvalidDataException("Проверь HTTPS-ссылку на подписку.");
            try {
                using (var client=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false, AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate })) {
                    client.Timeout=TimeSpan.FromSeconds(25); client.MaxResponseContentBufferSize=Limit;
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("sing-box/1.14.9 ZapretDesktop/1.1");
                    using (var response=await client.GetAsync(uri,token).ConfigureAwait(false)) {
                        response.EnsureSuccessStatusCode();
                        IEnumerable<string> values;
                        if (name=="" && response.Headers.TryGetValues("profile-title",out values)) name=Field(values.First());
                        string text=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var result=Parse(text,name=="" ? uri.Host : name,input);
                        if (response.Headers.TryGetValues("subscription-userinfo",out values)) result.Usage=Stats(values.First());
                        int hours;
                        if (response.Headers.TryGetValues("profile-update-interval",out values) && Int32.TryParse(values.First(),out hours) && hours>0 && hours<=720)
                            result.RefreshHours=hours;
                        if (response.Headers.TryGetValues("announce",out values)) result.Announcement=Field(values.First());
                        return result;
                    }
                }
            } catch (InvalidDataException) { throw; }
            catch { token.ThrowIfCancellationRequested(); throw new InvalidDataException("Не удалось загрузить подписку. Проверь срок действия и прямую HTTPS-ссылку без переадресации."); }
        }

        internal static VpnSubscription Parse(string text,string name,string url)
        {
            var sub=new VpnSubscription { Url=url,Name=name=="" ? "Мои серверы" : name,Updated=DateTime.Now.ToString("dd.MM.yyyy HH:mm"),Nodes=new List<VpnNode>() };
            try {
                if (text.Length>Limit) throw new FormatException();
                text=text.Trim().TrimStart('\uFEFF');
                if (!IsClash(text) && !text.Contains("://") && !text.StartsWith("{") && !text.StartsWith("[")) text=Decode(text).Trim();
                if (IsClash(text)) ReadClash(text,sub);
                else if (text.StartsWith("{") || text.StartsWith("[")) {
                    var value=VpnProfiles.Json.DeserializeObject(text);
                    foreach (var item in value as object[] ?? new[]{value}) {
                        var obj=item as Map;
                        if (obj==null) continue;
                        foreach (var outbound in obj.ContainsKey("outbounds") ? (object[])obj["outbounds"] : new object[]{obj}) {
                            var raw=outbound as Map;
                            if (raw==null) continue;
                            if (raw.ContainsKey("protocol")) {
                                if (new[]{"freedom","blackhole","dns"}.Contains(Get(raw,"protocol"))) continue;
                                try { raw=FromXray(raw,Get(obj,"remarks")); } catch { sub.Skipped++; continue; }
                            }
                            if (!Types.Contains(Get(raw,"type"))) {
                                if (!new[]{"selector","urltest","direct","block","dns"}.Contains(Get(raw,"type"))) sub.Skipped++;
                                continue;
                            }
                            try { Add(sub,raw); } catch { sub.Skipped++; }
                        }
                    }
                } else foreach (string line in text.Split('\n').Select(l=>l.Trim()).Where(l=>l!="" && !l.StartsWith("#"))) {
                    if (line.Length>32768 || !line.Contains("://")) { sub.Skipped++; continue; }
                    try { Add(sub,Link(line)); } catch { sub.Skipped++; }
                }
            } catch { throw new InvalidDataException("Не удалось разобрать подписку. Нужны ссылки серверов, Base64, Clash YAML или JSON sing-box / Xray."); }
            if (sub.Nodes.Count==0) throw new InvalidDataException("Нет поддерживаемых серверов. Проверь формат подписки или вставь ссылку сервера.");
            return sub;
        }

        static void Add(VpnSubscription sub,Map raw)
        {
            if (sub.Nodes.Count>=1000) throw new FormatException();
            var node=Sanitize(raw);
            string name=Clean(Get(raw,"tag"));
            if (name=="") name=node["server"].ToString();
            string identity=String.Join("\n",sub.Url??sub.Name,name,node["type"],node["server"],node["server_port"]);
            if (node.ContainsKey("transport") && Get((Map)node["transport"],"type")=="xhttp") identity+="\nxhttp";
            string key;
            using (var sha=SHA256.Create()) key=Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(identity)));
            if (sub.Nodes.Any(n=>n.Key==key)) throw new FormatException();
            string country=Get(raw,"country",Get(raw,"country_code")).ToUpperInvariant();
            sub.Nodes.Add(new VpnNode { Name=name,Key=key,Outbound=node,CountryCode=System.Text.RegularExpressions.Regex.IsMatch(country,"^[A-Z]{2}$") ? country : null });
        }

        // Import only connection fields. Never run a provider's inbounds, scripts,
        // DNS, certificate paths, routing, management API, or logging configuration.
        static Map Pick(Map source,string keys)
        {
            var output=new Map();
            foreach (string key in keys.Split(' ')) if (source.ContainsKey(key)) {
                object v=source[key];
                if (v is string || v is bool || v is int || v is long)
                    output[key]=v;
                else if (v is System.Collections.IList && ((System.Collections.IList)v).Cast<object>().All(x=>x is string))
                    output[key]=((System.Collections.IList)v).Cast<string>().ToArray();
                else throw new FormatException();
            }
            return output;
        }
        internal static Map Sanitize(Map raw)
        {
            string type=Get(raw,"type"), host=Get(raw,"server");
            int port;
            if (!Types.Contains(type) || Uri.CheckHostName(host)==UriHostNameType.Unknown || !Int32.TryParse(Get(raw,"server_port"),out port) || port<1 || port>65535)
                throw new FormatException();
            if (raw.ContainsKey("plugin") || raw.ContainsKey("detour")) throw new FormatException();
            var result=Pick(raw,"type server uuid password username method flow security alter_id packet_encoding network version congestion_control udp_relay_mode zero_rtt_handshake up_mbps down_mbps global_padding authenticated_length");
            result["server_port"]=port; result["tag"]="vpn";
            if (new[]{"vless","vmess","tuic"}.Contains(type)) {
                Guid uuid; if (!Guid.TryParse(Get(raw,"uuid"),out uuid)) throw new FormatException();
            }
            if (new[]{"shadowsocks","trojan","hysteria2","tuic","anytls"}.Contains(type) && Get(raw,"password")=="") throw new FormatException();
            if (raw.ContainsKey("tls")) {
                var tls=(Map)raw["tls"];
                if (Get(tls,"insecure").Equals("true",StringComparison.OrdinalIgnoreCase) || tls.ContainsKey("certificate_path") || tls.ContainsKey("client_key_path")) throw new FormatException();
                var safe=Pick(tls,"enabled server_name disable_sni alpn min_version max_version cipher_suites certificate certificate_public_key_sha256");
                if (tls.ContainsKey("utls")) safe["utls"]=Pick((Map)tls["utls"],"enabled fingerprint");
                if (tls.ContainsKey("reality")) safe["reality"]=Pick((Map)tls["reality"],"enabled public_key short_id");
                result["tls"]=safe;
            }
            if (raw.ContainsKey("transport")) {
                var t=(Map)raw["transport"];
                if (!new[]{"xhttp","ws","http","httpupgrade","grpc","quic"}.Contains(Get(t,"type"))) throw new FormatException();
                var safe=Pick(t,"type host mode path method service_name max_early_data early_data_header_name");
                if (Get(t,"type")=="xhttp") {
                    if (!new[]{"vless","vmess","trojan"}.Contains(type)) throw new FormatException();
                    if (t.ContainsKey("extra")) safe["extra"]=XhttpExtra((Map)t["extra"]);
                }
                if (t.ContainsKey("headers")) safe["headers"]=Pick((Map)t["headers"],"Host host User-Agent Origin Referer");
                result["transport"]=safe;
            }
            if (raw.ContainsKey("encryption")) {
                if (type!="vless" || !raw.ContainsKey("transport") || Get((Map)raw["transport"],"type")!="xhttp") throw new FormatException();
                result["encryption"]=Get(raw,"encryption");
            }
            if (raw.ContainsKey("obfs")) result["obfs"]=Pick((Map)raw["obfs"],"type password");
            if (raw.ContainsKey("multiplex")) result["multiplex"]=Pick((Map)raw["multiplex"],"enabled protocol max_connections min_streams max_streams padding");
            return result;
        }

        static Map FromXray(Map raw,string title)
        {
            string type=Get(raw,"protocol");
            bool uuid=type=="vless" || type=="vmess";
            if (!uuid && type!="trojan" && type!="shadowsocks") throw new FormatException();
            var settings=(Map)raw["settings"];
            var server=(Map)((object[])settings[uuid ? "vnext" : "servers"]).Single();
            var node=new Map { {"type",type},{"tag",title=="" ? Get(raw,"tag") : title},
                {"server",Get(server,"address")},{"server_port",server["port"]} };
            if (uuid) {
                var user=(Map)((object[])server["users"]).Single();
                node["uuid"]=Get(user,"id");
                if (type=="vless") {
                    if (Get(user,"encryption","none")!="none") node["encryption"]=Get(user,"encryption");
                    if (Get(user,"flow")!="") node["flow"]=Get(user,"flow");
                } else {
                    node["security"]=Get(user,"security","auto");
                    node["alter_id"]=Int32.Parse(Get(user,"alterId","0"));
                }
            } else {
                node["password"]=Get(server,"password");
                if (type=="shadowsocks") node["method"]=Get(server,"method");
            }
            if (!raw.ContainsKey("streamSettings")) return node;
            var stream=(Map)raw["streamSettings"];
            string security=Get(stream,"security","none"),network=Get(stream,"network","tcp");
            if (security=="tls" || security=="reality") {
                var opts=(Map)stream[security+"Settings"];
                if (Get(opts,"allowInsecure").Equals("true",StringComparison.OrdinalIgnoreCase)) throw new FormatException();
                var tls=new Map { {"enabled",true},{"server_name",Get(opts,"serverName")} };
                if (opts.ContainsKey("alpn")) tls["alpn"]=opts["alpn"];
                if (security=="reality" || Get(opts,"fingerprint")!="")
                    tls["utls"]=new Map { {"enabled",true},{"fingerprint",Get(opts,"fingerprint","chrome")} };
                if (security=="reality") tls["reality"]=new Map { {"enabled",true},
                    {"public_key",Get(opts,"publicKey",Get(opts,"password"))},{"short_id",Get(opts,"shortId")} };
                node["tls"]=tls;
            } else if (security!="none") throw new FormatException();
            if (network=="xhttp" || network=="splithttp") {
                var opts=(Map)stream[network+"Settings"];
                var transport=Pick(opts,"host path mode");
                transport["type"]="xhttp"; transport["extra"]=XhttpExtra(opts);
                node["transport"]=transport;
            }
            else if (network=="ws" || network=="grpc" || network=="httpupgrade") {
                var options=(Map)stream[network+"Settings"];
                var transport=new Map { {"type",network} };
                if (network=="grpc") transport["service_name"]=Get(options,"serviceName");
                else {
                    transport["path"]=Get(options,"path","/");
                    if (network=="httpupgrade") transport["host"]=Get(options,"host");
                    else if (Get(options,"host")!="") transport["headers"]=new Map { {"Host",Get(options,"host")} };
                    else if (options.ContainsKey("headers")) transport["headers"]=options["headers"];
                }
                node["transport"]=transport;
            } else if (network!="tcp" && network!="raw") throw new FormatException();
            return node;
        }

        static Map Link(string line)
        {
            string[] fragment=line.Split(new[]{'#'},2);
            string tag=fragment.Length==2 ? Uri.UnescapeDataString(fragment[1]) : "";
            string[] parts=fragment[0].Split(new[]{'?'},2);
            string address=parts[0], type=address.Substring(0,address.IndexOf(':')).ToLowerInvariant();
            if (type=="hy2") type="hysteria2";
            if (type=="socks5" || type=="socks5h") type="socks";
            var q=new Map(StringComparer.OrdinalIgnoreCase);
            if (parts.Length==2) foreach (string field in parts[1].Split('&')) {
                string[] kv=field.Split(new[]{'='},2);
                if (kv.Length==2) q[kv[0]]=Uri.UnescapeDataString(kv[1]);
            }
            var node=new Map { {"tag",tag} };
            if (q.ContainsKey("country")) node["country"]=q["country"];
            string network=Get(q,"type","tcp"),security=Get(q,"security","none");
            if (type=="vmess") {
                q=VpnProfiles.Json.Deserialize<Map>(Decode(address.Substring(8)));
                node["server"]=Get(q,"add").Trim('[',']'); node["server_port"]=Get(q,"port"); node["uuid"]=Get(q,"id");
                node["security"]=Get(q,"scy","auto"); node["tag"]=Get(q,"ps"); node["alter_id"]=Int32.Parse(Get(q,"aid","0"));
                network=Get(q,"net","tcp"); security=Get(q,"tls");
                if (network=="grpc") q["serviceName"]=Get(q,"path");
            } else {
                if (type=="ss") {
                    type="shadowsocks";
                    if (!address.Contains("@")) {
                        string decoded=Decode(address.Substring(5)); int at=decoded.LastIndexOf('@');
                        address="ss://"+Uri.EscapeDataString(decoded.Substring(0,at))+decoded.Substring(at);
                    }
                }
                var uri=new Uri(address);
                string user=Uri.UnescapeDataString(uri.UserInfo);
                node["server"]=uri.DnsSafeHost; node["server_port"]=uri.Port;
                if (type=="http" || type=="socks") {
                    if (type=="socks") node["version"]="5";
                    if (user!="") {
                        if (!user.Contains(":") && type=="socks") user=Decode(user);
                        var auth=user.Split(new[]{':'},2);
                        node["username"]=auth[0]; if (auth.Length>1) node["password"]=auth[1];
                    }
                } else if (type=="vless") {
                    if (Get(q,"encryption","none")!="none") node["encryption"]=Get(q,"encryption");
                    node["uuid"]=user;
                    if (Get(q,"flow")!="") node["flow"]=Get(q,"flow");
                } else if (type=="shadowsocks" || type=="tuic") {
                    if (!user.Contains(":")) user=Decode(user);
                    var pair=user.Split(new[]{':'},2);
                    node[type=="tuic" ? "uuid" : "method"]=pair[0]; node["password"]=pair[1];
                    if (type=="tuic") node["congestion_control"]=Get(q,"congestion_control","cubic");
                } else if (new[]{"trojan","anytls","hysteria2"}.Contains(type)) node["password"]=user;
                else throw new FormatException();
            }
            node["type"]=type;
            if (q.ContainsKey("plugin") || new[]{"true","1"}.Contains(Get(q,"insecure").ToLowerInvariant()) ||
                new[]{"true","1"}.Contains(Get(q,"allowInsecure").ToLowerInvariant())) throw new FormatException();
            if (type=="hysteria2" && Get(q,"obfs")!="") node["obfs"]=new Map { {"type",Get(q,"obfs")},{"password",Get(q,"obfs-password")} };
            if (security=="tls" || security=="reality" || new[]{"trojan","hysteria2","tuic","anytls"}.Contains(type)) {
                var tls=new Map { {"enabled",true} };
                string sni=Get(q,"sni"); if (sni=="") sni=Get(q,"peer",Get(q,"host"));
                if (sni!="") tls["server_name"]=sni;
                if (Get(q,"alpn")!="") tls["alpn"]=Get(q,"alpn").Split(',');
                if (security=="reality" || Get(q,"fp")!="") tls["utls"]=new Map { {"enabled",true},{"fingerprint",Get(q,"fp","chrome")} };
                if (security=="reality") {
                    if (Get(q,"pbk")=="") throw new FormatException();
                    tls["reality"]=new Map { {"enabled",true},{"public_key",Get(q,"pbk")},{"short_id",Get(q,"sid")} };
                }
                node["tls"]=tls;
            } else if (security!="" && security!="none") throw new FormatException();
            if (network=="h2") network="http";
            if (network=="splithttp") network="xhttp";
            if (network!="tcp" && network!="raw" && network!="none" && network!="") {
                var transport=new Map { {"type",network} };
                if (network=="grpc") transport["service_name"]=Get(q,"serviceName");
                if (network=="xhttp") {
                    transport["path"]=Get(q,"path","/"); transport["host"]=Get(q,"host"); transport["mode"]=Get(q,"mode","auto");
                    if (Get(q,"extra")!="") transport["extra"]=XhttpExtra(VpnProfiles.Json.Deserialize<Map>(Get(q,"extra")));
                }
                if (network=="ws" || network=="httpupgrade" || network=="http") {
                    transport["path"]=Get(q,"path","/");
                    if (Get(q,"host")!="") {
                        if (network=="ws") transport["headers"]=new Map { {"Host",Get(q,"host")} };
                        else transport["host"]=Get(q,"host");
                    }
                }
                node["transport"]=transport;
            }
            return node;
        }
    }
}
