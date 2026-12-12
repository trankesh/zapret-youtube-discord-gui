using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZapretDesktop
{
    internal enum RouteMode { Default, Zapret, Exclude, Vpn }

    internal sealed class DomainRoutes
    {
        const string Placeholder = "domain.example.abc";
        readonly string includePath, excludePath, vpnPath;
        readonly string originalInclude, originalExclude, originalVpn;
        readonly string servicePath,serviceInclude,serviceExclude;
        readonly string originalServices,originalServiceInclude,originalServiceExclude;
        readonly Dictionary<string,RouteMode> services=new Dictionary<string,RouteMode>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,RouteMode> serviceEdits=new Dictionary<string,RouteMode>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, RouteMode> edits=new Dictionary<string, RouteMode>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> include, exclude, vpn;

        internal DomainRoutes(string root)
        {
            includePath=Path.Combine(root,"lists","list-general-user.txt");
            excludePath=Path.Combine(root,"lists","list-exclude-user.txt");
            vpnPath=Path.Combine(root,"lists","list-vpn-user.txt");
            originalVpn=Read(vpnPath);
            vpn=Domains(originalVpn);
            originalInclude=Read(includePath);
            originalExclude=Read(excludePath);
            include=Domains(originalInclude);
            exclude=Domains(originalExclude);
            servicePath=Path.Combine(root,"lists","routes-services.tsv");
            serviceInclude=Path.Combine(root,"lists","list-general-services.txt");
            serviceExclude=Path.Combine(root,"lists","list-exclude-services.txt");
            originalServices=Read(servicePath);
            originalServiceInclude=Read(serviceInclude);
            originalServiceExclude=Read(serviceExclude);
            foreach (string line in Lines(originalServices)) {
                if (String.IsNullOrWhiteSpace(line)) continue;
                var parts=line.Split('\t');
                RouteMode mode;
                if (parts.Length!=2 || Normalize(parts[0])!=parts[0] || !Enum.TryParse(parts[1],out mode) ||
                    !Enum.IsDefined(typeof(RouteMode),mode) || mode==RouteMode.Default || services.ContainsKey(parts[0]))
                    throw new InvalidDataException("Проверь формат правил в routes-services.tsv.");
                services.Add(parts[0],mode);
            }
        }

        static string Read(string path) { return File.Exists(path) ? File.ReadAllText(path) : null; }
        static string[] Lines(string text) { return Regex.Split(text ?? "",@"\r\n|\n|\r"); }
        static string Entry(string line) { return Normalize(line.Split('#')[0]); }
        static HashSet<string> Domains(string text)
        {
            return new HashSet<string>(Lines(text).Select(Entry).Where(entry=>entry!=null),StringComparer.OrdinalIgnoreCase);
        }

        internal static string Normalize(string input)
        {
            string value=(input ?? "").Trim().TrimEnd('.');
            if (value.Length==0) return null;
            Uri uri;
            if (value.IndexOf("://",StringComparison.Ordinal)>=0) {
                if (!Uri.TryCreate(value,UriKind.Absolute,out uri) || uri.Scheme!="http" && uri.Scheme!="https") return null;
                value=uri.DnsSafeHost.TrimEnd('.');
            }
            try { value=new IdnMapping().GetAscii(value).ToLowerInvariant(); }
            catch (ArgumentException) { return null; }
            if (value.Length>253 || !value.Contains(".") ||
                !Regex.IsMatch(value,@"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$")) return null;
            System.Net.IPAddress ip;
            return System.Net.IPAddress.TryParse(value,out ip) ? null : value;
        }

        internal static string[] ParsePreset(string text)
        {
            return Lines(text).Select(Entry).Where(entry=>entry!=null).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal bool Dirty { get { return edits.Count>0 || serviceEdits.Count>0; } }
        internal RouteMode PersonalMode(string domain)
        {
            RouteMode changed;
            if (edits.TryGetValue(domain,out changed)) return changed;
            if (vpn.Contains(domain)) return RouteMode.Vpn;
            return exclude.Contains(domain) ? RouteMode.Exclude : include.Contains(domain) ? RouteMode.Zapret : RouteMode.Default;
        }
        internal RouteMode ServiceMode(string domain)
        {
            RouteMode mode;
            return serviceEdits.TryGetValue(domain,out mode) || services.TryGetValue(domain,out mode) ? mode : RouteMode.Default;
        }
        internal RouteMode Mode(string domain)
        {
            var personal=PersonalMode(domain);
            return personal==RouteMode.Default ? ServiceMode(domain) : personal;
        }
        internal IEnumerable<string> Personal
        {
            get { return include.Concat(exclude).Concat(vpn).Concat(edits.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(domain=>domain!=Placeholder && PersonalMode(domain)!=RouteMode.Default).OrderBy(domain=>domain,StringComparer.OrdinalIgnoreCase); }
        }
        internal IEnumerable<string> Services
        {
            get { return services.Keys.Union(serviceEdits.Keys).Where(d=>ServiceMode(d)!=RouteMode.Default).OrderBy(d=>d,StringComparer.Ordinal); }
        }
        internal IEnumerable<string> Configured
        {
            get { return Personal.Union(Services); }
        }
        internal void SetService(IEnumerable<string> domains,RouteMode mode)
        {
            foreach (string domain in domains) {
                if (domain==Placeholder || Normalize(domain)!=domain) throw new InvalidDataException("Проверь имя домена.");
                RouteMode original;
                services.TryGetValue(domain,out original);
                if (mode==original) serviceEdits.Remove(domain);
                else serviceEdits[domain]=mode;
            }
        }

        internal void Set(IEnumerable<string> domains, RouteMode mode)
        {
            foreach (string domain in domains) {
                if (domain==Placeholder || Normalize(domain)!=domain) throw new InvalidDataException("Проверь имя домена.");
                if ((mode==RouteMode.Zapret)==include.Contains(domain) && (mode==RouteMode.Vpn)==vpn.Contains(domain)
                    && Belongs(mode,RouteMode.Exclude)==exclude.Contains(domain))
                    edits.Remove(domain);
                else edits[domain]=mode;
            }
        }

        // VPN domains also bypass the Flowseal host lists, including Re:filter.
        static bool Belongs(RouteMode mode,RouteMode destination)
        {
            return mode==destination || mode==RouteMode.Vpn && destination==RouteMode.Exclude;
        }

        string Render(string original,RouteMode destination)
        {
            var written=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lines=new List<string>();
            foreach (string line in Lines(original)) {
                string domain=Entry(line);
                RouteMode mode;
                if (domain==null || !edits.TryGetValue(domain,out mode)) lines.Add(line);
                else if (Belongs(mode,destination) && written.Add(domain)) lines.Add(line);
            }
            while (lines.Count>0 && lines[lines.Count-1].Length==0) lines.RemoveAt(lines.Count-1);
            lines.AddRange(edits.Where(change=>Belongs(change.Value,destination) && written.Add(change.Key)).Select(change=>change.Key).OrderBy(domain=>domain));
            if (destination!=RouteMode.Vpn && lines.All(line=>Entry(line)==null)) lines.Add(Placeholder);
            return String.Join("\r\n",lines)+"\r\n";
        }

        // Keep overridden service rules in the catalog so removing a personal override restores them.
        string ServiceList(RouteMode destination)
        {
            var active=Services.Where(d=>PersonalMode(d)==RouteMode.Default && Belongs(ServiceMode(d),destination));
            return String.Join("\r\n",active.DefaultIfEmpty(Placeholder))+"\r\n";
        }
        internal static void SyncServiceLists(string root)
        {
            var routes=new DomainRoutes(root);
            routes.Save(true);
        }
        internal void Save() { Save(false); }
        void Save(bool sync)
        {
            if (!Dirty && !sync) return;
            if (Read(includePath)!=originalInclude || Read(excludePath)!=originalExclude || Read(vpnPath)!=originalVpn ||
                Read(servicePath)!=originalServices || Read(serviceInclude)!=originalServiceInclude || Read(serviceExclude)!=originalServiceExclude)
                throw new IOException("Файлы изменились в другой программе. Открой вкладку заново и повтори правки.");
            string nextInclude=Render(originalInclude,RouteMode.Zapret);
            string nextExclude=Render(originalExclude,RouteMode.Exclude);
            bool saveInclude=edits.Any(change=>include.Contains(change.Key) || change.Value==RouteMode.Zapret);
            bool saveExclude=edits.Any(change=>exclude.Contains(change.Key) || Belongs(change.Value,RouteMode.Exclude));
            bool saveVpn=edits.Any(change=>vpn.Contains(change.Key) || change.Value==RouteMode.Vpn);
            var undo=new Stack<Action>();
            Action<string,string,string> write=(path,before,after)=>{
                if (before==after) return;
                Bundle.WriteBackup(path,after);
                undo.Push(()=>{
                    if (Read(path)!=after) return;
                    if (before==null) File.Delete(path);
                    else File.Replace(path+".ui-backup",path,null);
                });
            };
            try {
                if (saveInclude) write(includePath,originalInclude,nextInclude);
                if (saveExclude) write(excludePath,originalExclude,nextExclude);
                if (saveVpn) write(vpnPath,originalVpn,Render(originalVpn,RouteMode.Vpn));
                if (sync || serviceEdits.Count>0 || originalServices!=null) {
                    write(serviceInclude,originalServiceInclude,ServiceList(RouteMode.Zapret));
                    write(serviceExclude,originalServiceExclude,ServiceList(RouteMode.Exclude));
                    if (serviceEdits.Count>0)
                        write(servicePath,originalServices,String.Concat(Services.Select(d=>d+"\t"+ServiceMode(d)+"\r\n")));
                }
            }
            catch {
                while (undo.Count>0) undo.Pop()();
                throw;
            }
        }
    }
}
