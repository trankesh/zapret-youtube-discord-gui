using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZapretDesktop
{
    internal static class Flowseal2
    {
        internal static readonly string[] YoutubeModes = { "disabled", "ws-fake", "ws-disorder", "ws-disorder2" };
        internal static readonly string[] RequiredLua = { "blobs.lua", "zapret-lib.lua", "zapret-antidpi.lua", "wssize-compensate.lua", "wssize-retry.lua" };
        static string SettingsPath(string root) { return Path.Combine(root, "utils", "youtube_ws.enabled"); }

        internal static string YoutubeMode(string root)
        {
            string path = SettingsPath(root);
            if (!File.Exists(path)) return "ws-disorder";
            var matches = Regex.Matches(File.ReadAllText(path), @"(?im)^mode=([a-z][a-z0-9-]*)\r?$");
            string mode = matches.Count == 0 ? "" : matches[matches.Count - 1].Groups[1].Value.ToLowerInvariant();
            return YoutubeModes.Contains(mode) ? mode : "disabled";
        }

        internal static void SaveYoutubeMode(string root, string mode)
        {
            if (!YoutubeModes.Contains(mode)) throw new InvalidDataException("Выбери режим YouTube WS.");
            Bundle.WriteBackup(SettingsPath(root), "mode=" + mode + "\r\n");
        }

        internal static string ExpandYoutube(string args, string lua, string mode)
        {
            string options = "", profile = "";
            if (mode != "disabled") {
                options = "--wf-tcp-empty=1 --ipcache-hostname=1 --lua-init=@" + Engine.Quote(lua + "wssize-compensate.lua") +
                    " --lua-init=@" + Engine.Quote(lua + "wssize-retry.lua");
                string actions;
                switch (mode) {
                    case "ws-fake":
                        options += " --blob=gz:0x00000000";
                        actions = "--lua-desync=fake:blob=gz:tcp_seq=-10000:tcp_ack=-66000:ip_id=zero:repeats=5 --lua-desync=multidisorder:pos=1,midsld:ip_id=zero";
                        break;
                    case "ws-disorder2":
                        actions = "--lua-desync=multidisorder:pos=1,sld+2,midsld+2,endhost-3:ip_id=zero";
                        break;
                    default:
                        actions = "--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero";
                        break;
                }
                profile = "--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all --in-range=-s1 " +
                    "--lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x --lua-desync=wssize:wsize=1:scale=1 " +
                    "--payload=tls_client_hello " + actions + " --new";
            }
            return args.Replace("%YoutubeWSOptions%", options).Replace("%YoutubeWSProfile%", profile);
        }

        internal static Dictionary<string, string> Blobs(string root)
        {
            string source = File.ReadAllText(Path.Combine(root, "lua", "blobs.lua"));
            var table = Regex.Match(source, @"(?ms)^local\s+blobs\s*=\s*\{(.*?)^\s*\}");
            var blobs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match entry in Regex.Matches(table.Groups[1].Value, @"(?m)^\s*(\w+)\s*=\s*""([^""/\\:]+\.bin)"""))
                blobs.Add(entry.Groups[1].Value, entry.Groups[2].Value);
            return blobs;
        }

        internal static void ValidateBlobs(string root)
        {
            foreach (string file in Blobs(root).Values.Distinct())
                if (!File.Exists(Path.Combine(root, "bin", file)) || new FileInfo(Path.Combine(root, "bin", file)).Length == 0)
                    throw new InvalidDataException("Для blobs.lua нужен непустой файл " + file + " в папке bin.");
        }
    }
}
