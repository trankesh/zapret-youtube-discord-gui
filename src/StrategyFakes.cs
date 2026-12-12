using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ZapretDesktop
{
    internal static class StrategyFakes
    {
        // Only file-backed arguments in the bundle's bin folder are selectable.
        static readonly Regex FileOption = new Regex(@"(?<=^|\s)(--dpi-desync-fake-[\w-]+=)""([^""]+\.bin)""", RegexOptions.IgnoreCase);
        static readonly Regex LuaReference = new Regex(@"(:(?:blob|seqovl_pattern|pattern)=)([a-zA-Z0-9_]+)(?=:|\s|$)");

        static bool InBin(string path, string root)
        {
            return String.Equals(Path.GetDirectoryName(path), Path.GetFullPath(Path.Combine(root, "bin")), StringComparison.OrdinalIgnoreCase);
        }

        public static string[] Slots(string raw, string root)
        {
            if (IsLua(raw)) {
                var blobs=Flowseal2.Blobs(root);
                return LuaReference.Matches(raw).Cast<Match>().Select(m=>m.Groups[2].Value)
                    .Where(blobs.ContainsKey).Distinct(StringComparer.Ordinal).ToArray();
            }
            return FileOption.Matches(raw).Cast<Match>().Select(m => m.Groups[2].Value)
                .Where(path => InBin(path, root)).Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        static bool IsLua(string raw) { return raw.StartsWith("--chdir ",StringComparison.Ordinal); }

        public static string OriginalFile(string root,string raw,string slot)
        {
            return IsLua(raw) ? Flowseal2.Blobs(root)[slot] : slot;
        }

        static string MapPath(Strategy strategy, string root)
        {
            return Path.Combine(root, "utils", Path.GetFileName(strategy.File) + ".gui-fakes.json");
        }

        public static Dictionary<string,string> Read(Strategy strategy, string root)
        {
            string path = MapPath(strategy, root);
            var stored=File.Exists(path) ? new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(path)) : null;
            return stored ?? new Dictionary<string,string>();
        }

        static string Source(string root, string file)
        {
            if (String.IsNullOrWhiteSpace(file) || file != Path.GetFileName(file) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Недопустимое имя пакета.");
            string path = Path.GetFullPath(Path.Combine(root,"bin",file));
            if (!File.Exists(path)) throw new FileNotFoundException("Выбранный файл пакета отсутствует.",path);
            if (new FileInfo(path).Length==0) throw new InvalidDataException("Пакет пуст: " + file);
            return path;
        }

        public static string CurrentActive(string root,string file,IEnumerable<string> options)
        {
            string path=Path.Combine(root,"bin",file);
            if (!File.Exists(path)) return null;
            var bytes=File.ReadAllBytes(path);
            return options.FirstOrDefault(name=>bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"bin",name))));
        }

        public static void SetActive(string root,string slot,string file)
        {
            if (slot!="ACTIVE_DISCORD_UDP.bin" && slot!="ACTIVE_GAME_UDP.bin")
                throw new InvalidDataException("Неизвестный активный пакет.");
            string dest=Path.Combine(root,"bin",slot);
            string temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.Copy(Source(root,file),temp);
                if (File.Exists(dest)) File.Replace(temp,dest,dest+".ui-backup");
                else File.Move(temp,dest);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public static void Set(Strategy strategy, string root, string slot, string file)
        {
            string raw=Bundle.RawArguments(strategy,root,GameFilter.Read(root));
            if (!Slots(raw, root).Contains(slot, IsLua(raw) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Выбранная стратегия не использует этот пакет.");
            var map = Read(strategy, root);
            if (file == null) map.Remove(slot);
            else { Source(root,file); map[slot] = file; }
            Bundle.WriteBackup(MapPath(strategy,root), new JavaScriptSerializer().Serialize(map));
        }

        public static string Apply(Strategy strategy, string root, string raw)
        {
            var map = Read(strategy,root);
            if (map.Count==0) return raw;
            if (IsLua(raw)) return ApplyLua(root,raw,map);
            return FileOption.Replace(raw, m => {
                string path = m.Groups[2].Value, file;
                if (!InBin(path,root) || !map.TryGetValue(Path.GetFileName(path),out file)) return m.Value;
                return m.Groups[1].Value + "\"" + Source(root,file) + "\"";
            });
        }

        static string ApplyLua(string root,string raw,Dictionary<string,string> map)
        {
            var blobs=Flowseal2.Blobs(root);
            var replacements=new Dictionary<string,string>(StringComparer.Ordinal);
            var options=new List<string>();
            string rewritten=LuaReference.Replace(raw,m=>{
                string slot=m.Groups[2].Value, file, alias;
                if (!blobs.ContainsKey(slot) || !map.TryGetValue(slot,out file)) return m.Value;
                if (!replacements.TryGetValue(slot,out alias)) {
                    alias="zapret_gui_override_"+slot;
                    replacements.Add(slot,alias);
                    options.Add("--blob="+alias+":@"+Engine.Quote(Source(root,file)));
                }
                return m.Groups[1].Value+alias;
            });
            return options.Count==0 ? raw : String.Join(" ",options)+" "+rewritten;
        }
    }
}
