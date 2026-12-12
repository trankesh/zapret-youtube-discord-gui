using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ZapretDesktop
{
    internal static class RegistryRoutes
    {
        internal const string SourcePage="https://github.com/1andrevich/Re-filter-lists";
        const string Feed="https://raw.githubusercontent.com/1andrevich/Re-filter-lists/main/domains_all.lst";
        const string CacheName="list-rkn-refilter.txt";
        const int MinimumEntries=1000;
        static readonly Regex ProfileBoundary=new Regex(@"(\s+--new(?=\s|$))",RegexOptions.CultureInvariant);
        static readonly Regex Template=new Regex(@"(?:^|\s)--template=([\w.-]+)(?=\s|$)",RegexOptions.CultureInvariant);
        static readonly Regex Import=new Regex(@"(?:^|\s)--import=([\w.-]+)(?=\s|$)",RegexOptions.CultureInvariant);
        static readonly char[] InvalidFeedCharacters={':','/','\\','*','#'};

        internal static string Cache(string root) { return Path.Combine(root,"lists",CacheName); }
        static string Flag(string root) { return Path.Combine(root,"utils","refilter-registry.enabled"); }
        internal static bool Enabled(string root) { return File.Exists(Flag(root)); }
        internal static bool Available(string root) { return File.Exists(Cache(root)) && new FileInfo(Cache(root)).Length>0; }
        internal static void SetEnabled(string root,bool value)
        {
            if (value) {
                if (!Available(root)) throw new InvalidOperationException("Сначала загрузи список Re:filter.");
                if (!Enabled(root)) Bundle.WriteBackup(Flag(root),"enabled\r\n");
            } else File.Delete(Flag(root));
        }

        internal static async Task<string[]> Download(CancellationToken token)
        {
            string text=await HostsUpdate.Download(Feed,token,8*1024*1024).ConfigureAwait(false);
            return await Task.Run(()=>ParseFeed(text,token),token).ConfigureAwait(false);
        }

        internal static string[] ParseFeed(string text,CancellationToken token)
        {
            var domains=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int total=0,bad=0;
            using (var reader=new StringReader(text)) {
                string line;
                while ((line=reader.ReadLine())!=null) {
                    token.ThrowIfCancellationRequested();
                    line=line.Trim();
                    if (line.Length==0 || line.StartsWith("#",StringComparison.Ordinal)) continue;
                    total++;
                    string domain=line.IndexOfAny(InvalidFeedCharacters)<0 ? DomainRoutes.Normalize(line) : null;
                    if (domain==null) bad++;
                    else domains.Add(domain);
                }
            }
            if (domains.Count<MinimumEntries || bad>total/10)
                throw new InvalidDataException("Re:filter вернул неполный список или изменил его формат.");
            return domains.OrderBy(domain=>domain,StringComparer.Ordinal).ToArray();
        }

        internal static string Apply(string root,string arguments)
        {
            bool useRegistry=Enabled(root) && Available(root);
            string lists=Path.GetFullPath(Path.Combine(root,"lists"));
            string serviceInclude=Path.Combine(lists,"list-general-services.txt");
            string serviceExclude=Path.Combine(lists,"list-exclude-services.txt");
            bool useServices=File.Exists(serviceInclude) && File.Exists(serviceExclude);
            if (!useRegistry && !useServices) return arguments;
            string include=Option("hostlist",Path.Combine(lists,"list-general-user.txt"));
            string exclude=Option("hostlist-exclude",Path.Combine(lists,"list-exclude-user.txt"));
            string registry=Option("hostlist",Path.Combine(lists,CacheName));
            string[] sections=ProfileBoundary.Split(arguments);
            var templates=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (string section in sections) {
                var match=Template.Match(section);
                if (match.Success) templates[match.Groups[1].Value]=section;
            }
            for (int i=0;i<sections.Length;i+=2) {
                string section=sections[i];
                bool general=ContainsOption(section,include);
                // Dedicated domain profiles (e.g. YouTube) may not import the general exclusion template.
                if (!general && !(useServices && Regex.IsMatch(section,@"(?<!\S)--hostlist(?:-domains)?=",RegexOptions.IgnoreCase))) continue;
                if (!HasExclusion(section,exclude,templates,new HashSet<string>(StringComparer.Ordinal))) {
                    if (!File.Exists(Path.Combine(lists,"list-exclude-user.txt")))
                        throw new FileNotFoundException("Не найден пользовательский список исключений. Он нужен для приоритета личных правил.");
                    section+=" "+exclude;
                }
                sections[i]=general && useRegistry && !ContainsOption(section,registry) ? section+" "+registry : section;
            }
            string result=String.Concat(sections);
            if (!useServices) return result;
            result=AppendList(result,include,Option("hostlist",serviceInclude));
            return AppendList(result,exclude,Option("hostlist-exclude",serviceExclude));
        }

        static string AppendList(string args,string anchor,string extra)
        {
            return Regex.Replace(args,@"(?<!\S)"+Regex.Escape(anchor)+@"(?=\s|$)",m=>m.Value+" "+extra,
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        static string Option(string name,string path) { return "--"+name+"="+Engine.Quote(path); }
        static bool ContainsOption(string section,string option)
        {
            return Regex.IsMatch(section,@"(?:^|\s)"+Regex.Escape(option)+@"(?=\s|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        static bool HasExclusion(string section,string exclude,Dictionary<string,string> templates,HashSet<string> visited)
        {
            if (ContainsOption(section,exclude)) return true;
            foreach (Match import in Import.Matches(section)) {
                string key=import.Groups[1].Value, template;
                if (visited.Add(key) && templates.TryGetValue(key,out template) && HasExclusion(template,exclude,templates,visited)) return true;
            }
            return false;
        }
    }
}
