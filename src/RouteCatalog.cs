using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZapretDesktop
{
    internal sealed class RoutePreset
    {
        internal readonly string Name,Category;
        internal readonly string[] Domains;
        internal readonly bool Popular;
        readonly string search;

        internal RoutePreset(string name,string category,string aliases,string[] domains)
        {
            Name=name.TrimStart('*');
            Category=category;
            Popular=name.StartsWith("*");
            Domains=domains;
            search=Name+" "+aliases+" "+String.Join(" ",domains);
        }
        internal bool Matches(string query)
        {
            return search.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                query.Contains(".") && Domains.Any(d=>query.EndsWith("."+d,StringComparison.OrdinalIgnoreCase));
        }
    }

    internal static class RouteCatalog
    {
        static readonly Lazy<RoutePreset[]> cached=new Lazy<RoutePreset[]>(Load);
        internal static RoutePreset[] All { get { return cached.Value; } }

        static string Read(string path)
        {
            using (var stream=typeof(RouteCatalog).Assembly.GetManifestResourceStream("Routes."+path)) {
                if (stream==null) throw new InvalidDataException("Список не найден: "+path);
                using (var reader=new StreamReader(stream)) return reader.ReadToEnd();
            }
        }
        static RoutePreset[] Load()
        {
            var result=new List<RoutePreset>();
            string category=null;
            foreach (var line in Read("catalog.tsv").Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)) {
                if (line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]")) { category=line.Trim('[',']'); continue; }
                var fields=line.Split('\t');
                if (fields.Length!=3 || String.IsNullOrEmpty(category)) throw new InvalidDataException("Ошибка в каталоге сервисов.");
                var domains=new List<string>();
                foreach (string token in fields[2].Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)) {
                    if (Regex.IsMatch(token,@"^@[a-z0-9-]+$"))
                        domains.AddRange(DomainRoutes.ParsePreset(Read(token.Substring(1)+".txt")));
                    else if (DomainRoutes.Normalize(token)==token) domains.Add(token);
                    else throw new InvalidDataException("Ошибка в домене сервиса "+fields[0]+": "+token);
                }
                result.Add(new RoutePreset(fields[0],category,fields[1],domains.Distinct().ToArray()));
            }
            return result.ToArray();
        }
        internal static IEnumerable<RoutePreset> Filter(string category,string text)
        {
            string query=text.Trim();
            if (query.Contains("://")) query=DomainRoutes.Normalize(query) ?? query;
            var found=All.Where(p=>category==null || category==p.Category);
            if (query.Length>0) return found.Where(p=>p.Matches(query))
                .OrderByDescending(p=>p.Name.StartsWith(query,StringComparison.OrdinalIgnoreCase)).ThenBy(p=>p.Name);
            return category==null ? found.OrderByDescending(p=>p.Popular) : found.OrderBy(p=>p.Name);
        }
    }
}
