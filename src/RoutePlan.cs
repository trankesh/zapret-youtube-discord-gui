using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZapretDesktop
{
    // Predict the next connection from domain rules. IP and protocol filters are evaluated by winws at runtime.
    internal sealed class RoutePlan
    {
        readonly HashSet<string> hosts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> exclusions=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly bool zapret,vpn,all;
        readonly bool known;
        internal readonly bool LegacyService;
        internal RoutePlan(string root,string arguments,bool zapret,bool vpn,bool all,bool installed=false)
        {
            this.zapret=zapret;
            this.vpn=vpn;
            this.all=all;
            if (!zapret || arguments==null) return;
            LegacyService=installed && arguments.IndexOf("list-general-services.txt",StringComparison.OrdinalIgnoreCase)<0;
            string lists=Path.GetFullPath(Path.Combine(root,"lists"));
            var loaded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(arguments,@"(?<!\S)--hostlist(-exclude)?(-domains)?=(?:""([^""]*)""|(\S+))",RegexOptions.IgnoreCase)) {
                var target=m.Groups[1].Success ? exclusions : hosts;
                string value=m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value;
                if (m.Groups[2].Success) {
                    target.UnionWith(value.Split(',').Select(s=>s.Trim()));
                    continue;
                }
                if (!loaded.Add(m.Groups[1].Value+value) || value.EndsWith("-user.txt",StringComparison.OrdinalIgnoreCase)
                    || value.EndsWith("-services.txt",StringComparison.OrdinalIgnoreCase)) continue;
                if (!String.Equals(Path.GetDirectoryName(value),lists,StringComparison.OrdinalIgnoreCase) || !File.Exists(value)) continue;
                if (String.Equals(value,RegistryRoutes.Cache(root),StringComparison.OrdinalIgnoreCase)) {
                    var relevant=new HashSet<string>(RouteCatalog.All.SelectMany(p=>p.Domains).SelectMany(Suffixes),StringComparer.OrdinalIgnoreCase);
                    target.UnionWith(File.ReadLines(value).Where(relevant.Contains));
                } else target.UnionWith(DomainRoutes.ParsePreset(File.ReadAllText(value)));
            }
            known=true;
        }
        static IEnumerable<string> Suffixes(string domain)
        {
            int offset=0, dot;
            while ((dot=domain.IndexOf('.',offset))>=0) {
                yield return domain.Substring(offset);
                offset=dot+1;
            }
        }
        internal RouteMode Resolve(DomainRoutes rules,string domain)
        {
            foreach (string suffix in Suffixes(domain)) {
                var mode=rules.Mode(suffix);
                if (mode==RouteMode.Default) continue;
                if (mode==RouteMode.Vpn) return vpn ? RouteMode.Vpn : RouteMode.Exclude;
                return mode==RouteMode.Zapret && zapret ? RouteMode.Zapret : RouteMode.Exclude;
            }
            if (vpn && all) return RouteMode.Vpn;
            if (!zapret) return RouteMode.Exclude;
            if (!known) return RouteMode.Default;
            return Suffixes(domain).Any(hosts.Contains) && !Suffixes(domain).Any(exclusions.Contains)
                ? RouteMode.Zapret : RouteMode.Exclude;
        }
    }
}
