using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace ZapretDesktop
{
    internal static partial class VpnImport
    {
        static Map XhttpExtra(Map opts)
        {
            if (opts.ContainsKey("downloadSettings")) throw new FormatException();
            var extra=Pick(opts,"xPaddingBytes xPaddingObfsMode xPaddingKey xPaddingHeader xPaddingPlacement xPaddingMethod noGRPCHeader noSSEHeader scMaxEachPostBytes scMinPostsIntervalMs scMaxBufferedPosts scStreamUpServerSecs uplinkHTTPMethod sessionPlacement sessionKey seqPlacement seqKey uplinkDataPlacement uplinkDataKey");
            if (opts.ContainsKey("xmux")) extra["xmux"]=Pick((Map)opts["xmux"],"maxConcurrency maxConnections cMaxReuseTimes hMaxRequestTimes hMaxReusableSecs hKeepAlivePeriod");
            if (opts.ContainsKey("headers")) {
                var h=(Map)opts["headers"];
                if (h.Keys.Any(k=>!Regex.IsMatch(k,@"^[A-Za-z0-9-]{1,80}$") || !(h[k] is string) || Get(h,k).Any(Char.IsControl))) throw new FormatException();
                extra["headers"]=h;
            }
            return extra;
        }
        internal static VpnNode Bridge(string name,int port,string secret)
        {
            return new VpnNode { Name=name,Bridge=true,Outbound=new Map {
                {"type","socks"},{"server","127.0.0.1"},{"server_port",port},{"version","5"},{"username","client"},{"password",secret}
            }};
        }
        internal static string XrayConfig(VpnNode node,int port,string secret)
        {
            var n=Sanitize(node.Outbound);
            var transport=(Map)n["transport"];
            var opts=transport.ContainsKey("extra") ? (Map)transport["extra"] : new Map();
            opts["host"]=Get(transport,"host"); opts["path"]=Get(transport,"path","/"); opts["mode"]=Get(transport,"mode","auto");
            var stream=new Map { {"network","xhttp"},{"xhttpSettings",opts} };
            if (n.ContainsKey("tls") && Get((Map)n["tls"],"enabled")=="True") {
                var tls=(Map)n["tls"];
                var settings=new Map { {"serverName",Get(tls,"server_name")} };
                if (tls.ContainsKey("utls")) settings["fingerprint"]=Get((Map)tls["utls"],"fingerprint","chrome");
                if (tls.ContainsKey("certificate") || tls.ContainsKey("certificate_public_key_sha256")) throw new InvalidDataException("Для этого XHTTP-профиля нужен отдельный сертификат.");
                if (tls.ContainsKey("reality")) {
                    var r=(Map)tls["reality"];
                    settings["publicKey"]=Get(r,"public_key"); settings["shortId"]=Get(r,"short_id");
                    stream["security"]="reality"; stream["realitySettings"]=settings;
                } else {
                    if (tls.ContainsKey("alpn")) settings["alpn"]=tls["alpn"];
                    stream["security"]="tls"; stream["tlsSettings"]=settings;
                }
            }
            var server=new Map { {"address",n["server"]},{"port",n["server_port"]} };
            var protocol=Get(n,"type");
            bool trojan=protocol=="trojan";
            if (trojan) server["password"]=n["password"];
            else {
                var user=new Map { {"id",n["uuid"]} };
                if (protocol=="vless") { user["encryption"]=Get(n,"encryption","none"); user["flow"]=Get(n,"flow"); }
                else user["security"]=Get(n,"security","auto");
                server["users"]=new[]{user};
            }
            return VpnProfiles.Json.Serialize(new {
                log=new { loglevel="warning" },
                inbounds=new[]{new { listen="127.0.0.1",port=port,protocol="socks",
                    settings=new { auth="password",accounts=new[]{new { user="client",pass=secret }},udp=true,ip="127.0.0.1" } }},
                outbounds=new[]{new { protocol=protocol,settings=new Map { {trojan ? "servers" : "vnext",new[]{server}} },streamSettings=stream }}
            });
        }

        static bool IsClash(string text) { return Regex.IsMatch(text,@"(?m)^[ \t]*proxies\s*:"); }
        static readonly Lazy<Assembly> Yaml=new Lazy<Assembly>(()=>{
            using (var stream=typeof(VpnImport).Assembly.GetManifestResourceStream("Vpn.YamlDotNet.dll"))
            using (var bytes=new MemoryStream()) { stream.CopyTo(bytes); return Assembly.Load(bytes.ToArray()); }
        });

        // Parse events only. Aliases, type construction and external providers are never expanded.
        static object YamlValue(dynamic parser,int depth,ref int budget)
        {
            if (depth>18 || --budget<0) throw new FormatException();
            string kind=parser.Current.GetType().Name;
            if (kind=="Scalar") { string value=parser.Current.Value; parser.MoveNext(); return value; }
            if (kind=="MappingStart") {
                var map=new Map(); parser.MoveNext();
                while (parser.Current.GetType().Name!="MappingEnd") {
                    string key=(string)YamlValue(parser,depth+1,ref budget);
                    map.Add(key,YamlValue(parser,depth+1,ref budget));
                }
                parser.MoveNext(); return map;
            }
            if (kind=="SequenceStart") {
                var items=new List<object>(); parser.MoveNext();
                while (parser.Current.GetType().Name!="SequenceEnd") items.Add(YamlValue(parser,depth+1,ref budget));
                parser.MoveNext(); return items.ToArray();
            }
            throw new FormatException();
        }
        static void ReadClash(string text,VpnSubscription sub)
        {
            dynamic parser=Activator.CreateInstance(Yaml.Value.GetType("YamlDotNet.Core.Parser"),new StringReader(text));
            parser.MoveNext(); parser.MoveNext(); parser.MoveNext();
            int budget=90000;
            var root=(Map)YamlValue(parser,0,ref budget);
            foreach (var item in (object[])root["proxies"]) {
                try { Add(sub,ClashNode((Map)item)); } catch { sub.Skipped++; }
            }
        }
        static bool Yes(Map raw,string key) { return Get(raw,key).Equals("true",StringComparison.OrdinalIgnoreCase); }
        static Map ClashNode(Map raw)
        {
            string type=Get(raw,"type"),network=Get(raw,"network","tcp");
            if (type=="ss") type="shadowsocks";
            if (type=="socks5") type="socks";
            if (type=="hy2") type="hysteria2";
            if (!Types.Contains(type) || Yes(raw,"skip-cert-verify") || raw.ContainsKey("plugin") || raw.ContainsKey("dialer-proxy")) throw new FormatException();
            var n=Pick(raw,"server uuid username password flow country");
            n["type"]=type; n["server_port"]=Get(raw,"port"); n["tag"]=Get(raw,"name");
            if (type=="shadowsocks") n["method"]=Get(raw,"cipher");
            if (type=="vmess") { n["security"]=Get(raw,"cipher","auto"); n["alter_id"]=Int32.Parse(Get(raw,"alterId","0")); }
            if (type=="hysteria2" && raw.ContainsKey("obfs")) n["obfs"]=new Map { {"type",Get(raw,"obfs")},{"password",Get(raw,"obfs-password")} };
            if (Yes(raw,"tls") || raw.ContainsKey("reality-opts") || new[]{"hysteria2","tuic","anytls","trojan"}.Contains(type)) {
                var tls=new Map { {"enabled",true},{"server_name",Get(raw,"servername",Get(raw,"sni"))} };
                if (raw.ContainsKey("alpn")) tls["alpn"]=raw["alpn"];
                if (raw.ContainsKey("client-fingerprint") || raw.ContainsKey("reality-opts"))
                    tls["utls"]=new Map { {"enabled",true},{"fingerprint",Get(raw,"client-fingerprint","chrome")} };
                if (raw.ContainsKey("reality-opts")) {
                    var opts=(Map)raw["reality-opts"];
                    tls["reality"]=new Map { {"enabled",true},{"public_key",Get(opts,"public-key")},{"short_id",Get(opts,"short-id")} };
                }
                n["tls"]=tls;
            }
            if (network!="tcp" && network!="raw") {
                var opts=raw.ContainsKey(network+"-opts") ? (Map)raw[network+"-opts"] : new Map();
                var t=new Map { {"type",network} };
                if (network=="grpc") t["service_name"]=Get(opts,"grpc-service-name");
                else {
                    t["path"]=Get(opts,"path","/");
                    if (opts.ContainsKey("headers")) t["headers"]=opts["headers"];
                    if (network=="xhttp") { t["host"]=Get(opts,"host"); t["mode"]=Get(opts,"mode","auto"); }
                }
                n["transport"]=t;
            }
            return n;
        }
    }
}
