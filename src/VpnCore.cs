using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace ZapretDesktop
{
    internal static class VpnConfiguration
    {
        internal static string Build(VpnNode node,DomainRoutes routes,bool all)
        {
            var routeRules=new List<object> { new { port=53,action="hijack-dns" },new { action="sniff" } };
            if (node.Bridge) routeRules.Insert(0,new { process_path=node.HelperPath,action="route",outbound="direct" });
            var dnsRules=new List<object>();
            if (node.Bridge && !String.IsNullOrEmpty(node.Endpoint) && Uri.CheckHostName(node.Endpoint)==UriHostNameType.Dns)
                dnsRules.Add(new { domain=node.Endpoint,action="route",server="base" });
            // More specific rules precede a parent suffix, including explicit direct exceptions.
            var groups=routes.Configured.GroupBy(d=>new { Depth=d.Count(c=>c=='.'),Vpn=routes.Mode(d)==RouteMode.Vpn })
                .OrderByDescending(g=>g.Key.Depth);
            foreach (var group in groups) {
                var domains=group.ToArray();
                routeRules.Add(new { domain_suffix=domains,action="route",outbound=group.Key.Vpn ? "vpn" : "direct" });
                dnsRules.Add(new { domain_suffix=domains,action="route",server=group.Key.Vpn ? "remote" : "base" });
            }
            routeRules.Add(new { ip_is_private=true,action="route",outbound="direct" });
            var config=new {
                log=new { level="info",timestamp=false },
                dns=new {
                    servers=new object[] {
                        new { type="https",tag="base",server="1.1.1.1" },
                        new { type="https",tag="remote",server="1.1.1.1",detour="vpn" }
                    },
                    rules=dnsRules,reverse_mapping=true,final=all ? "remote" : "base"
                },
                inbounds=new[]{ new { type="tun",interface_name="ZapretVPN",address=new[]{"172.28.97.1/30","fd17:91:21::1/126"},
                    mtu=1400,auto_route=true,strict_route=true,stack="mixed" } },
                outbounds=new object[]{ new { type="direct",tag="direct" },VpnImport.Sanitize(node.Outbound) },
                route=new { auto_detect_interface=true,default_domain_resolver="base",rules=routeRules,final=all ? "vpn" : "direct" }
            };
            return VpnProfiles.Json.Serialize(config);
        }
    }

    internal sealed class VpnCore : IDisposable
    {
        internal const string Version="1.14.9";
        internal const string XrayFile="zapret-xray-26.11.9.exe";
        const string XrayHash="1CA7A2CF61BA2C5D20B21A80D405B57933939751081CB289F07BD8DDF7CC3185";
        const string BinaryHash="3B05BED4DCBFCAF2CEA3DE786486D8BCC0354582B104A31DB67C3A7C27FF9B2C";
        readonly string file;
        Process process;
        SafeFileHandle job;
        readonly bool xray;
        VpnCore helper;
        VpnFirewall firewall;
        internal VpnCore(string data) : this(data,false) {}
        VpnCore(string data,bool useXray)
        {
            xray=useXray;
            file=Path.Combine(data,"vpn",xray ? XrayFile : "sing-box-"+Version+".exe");
        }
        internal bool Running { get { return process!=null && !process.HasExited && (helper==null || helper.Running); } }
        internal bool UnexpectedExit { get { return process!=null && !Running; } }
        internal bool Locked { get { return firewall!=null; } }
        internal bool Engaged { get { return Running || Locked; } }
        internal string ActiveName { get; private set; }

        static void Verify(Stream stream,string expected)
        {
            using (var sha=SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=expected)
                    throw new InvalidDataException("Проверка ядра VPN не пройдена. Замени EXE приложения.");
        }
        string Expected { get { return xray ? XrayHash : BinaryHash; } }
        internal void Extract()
        {
            if (File.Exists(file)) {
                try { using (var input=File.OpenRead(file)) Verify(input,Expected); return; }
                catch (InvalidDataException) { }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp=file+"."+Guid.NewGuid().ToString("N");
            try {
                using (var source=typeof(VpnCore).Assembly.GetManifestResourceStream("Vpn.cores.zip"))
                using (var zip=new ZipArchive(source,ZipArchiveMode.Read))
                    zip.GetEntry(xray ? "xray.exe" : "sing-box.exe").ExtractToFile(temp);
                using (var input=File.OpenRead(temp)) Verify(input,Expected);
                if (File.Exists(file)) File.Replace(temp,file,null); else File.Move(temp,file);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        internal static void VerifyBundle()
        {
            using (var source=typeof(VpnCore).Assembly.GetManifestResourceStream("Vpn.cores.zip"))
            using (var zip=new ZipArchive(source,ZipArchiveMode.Read)) {
                using (var input=zip.GetEntry("sing-box.exe").Open()) Verify(input,BinaryHash);
                using (var input=zip.GetEntry("xray.exe").Open()) Verify(input,XrayHash);
            }
        }


        // A private job closes only the child started by this instance, even on a GUI crash.
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll")]
        static extern bool SetInformationJobObject(SafeFileHandle handle,int kind,byte[] buffer,int length);
        [DllImport("kernel32.dll")]
        static extern bool AssignProcessToJobObject(SafeFileHandle handle,IntPtr child);
        void Bind(Process child)
        {
            job=CreateJobObject(IntPtr.Zero,null);
            // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION, LimitFlags at byte 16.
            byte[] limits=new byte[144];
            BitConverter.GetBytes(0x2000).CopyTo(limits,16); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (job.IsInvalid || !SetInformationJobObject(job,9,limits,limits.Length) || !AssignProcessToJobObject(job,child.Handle))
                throw new InvalidOperationException("Windows не разрешила привязать VPN к приложению. Запуск отменён.");
        }

        internal async Task Start(VpnNode node,DomainRoutes routes,bool all,bool protect,CancellationToken token)
        {
            if (Engaged) throw new InvalidOperationException("Сначала отключи VPN.");
            Stop();
            try {
                if (node.Xhttp) {
                    var listener=new TcpListener(IPAddress.Loopback,0);
                    int port;
                    try { listener.Start(); port=((IPEndPoint)listener.LocalEndpoint).Port; }
                    finally { listener.Stop(); }
                    string secret=Guid.NewGuid().ToString("N");
                    helper=new VpnCore(Path.GetDirectoryName(Path.GetDirectoryName(file)),true);
                    await helper.Launch(node.Name,VpnImport.XrayConfig(node,port,secret),token);
                    string endpoint=node.Outbound["server"].ToString();
                    node=VpnImport.Bridge(node.Name,port,secret);
                    node.Endpoint=endpoint; node.HelperPath=helper.file;
                }
                await Launch(node.Name,VpnConfiguration.Build(node,routes,all),token);
                if (protect) firewall=VpnFirewall.Enable(file);
                if (!Running) throw new InvalidOperationException("Ядро VPN остановилось при запуске.");
            } catch { Stop(); throw; }
        }


        async Task Launch(string name,string config,CancellationToken token)
        {
            var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var child=new Process { EnableRaisingEvents=true,StartInfo=new ProcessStartInfo(file,xray ? "run -config stdin:" : "run --disable-color -c stdin") {
                WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true
            }};
            DataReceivedEventHandler status=(sender,e)=>{
                if (e.Data!=null && (xray ? e.Data.Contains("Xray ") && e.Data.Contains(" started") : e.Data.Contains("sing-box started"))) ready.TrySetResult(true);
            };
            child.OutputDataReceived+=status; child.ErrorDataReceived+=status;
            child.Exited+=(sender,e)=>ready.TrySetResult(false);
            try {
                await Task.Run((Action)Extract,token);
                using (var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    await Task.Run(()=>Verify(locked,Expected),token);
                    token.ThrowIfCancellationRequested();
                    child.Start();
                }
                process=child;
                Bind(child);
                child.BeginOutputReadLine(); child.BeginErrorReadLine();
                var input=child.StandardInput.BaseStream;
                byte[] payload=Encoding.UTF8.GetBytes(config);
                try { await input.WriteAsync(payload,0,payload.Length,token); }
                finally { Array.Clear(payload,0,payload.Length); child.StandardInput.Close(); }
                var finished=await Task.WhenAny(ready.Task,Task.Delay(15000,token));
                token.ThrowIfCancellationRequested();
                if (finished!=ready.Task || !ready.Task.Result || !Running)
                    throw new InvalidOperationException("Не удалось запустить туннель. Проверь параметры сервера и отключи другие VPN с TUN.");
                ActiveName=name;
            } catch {
                if (process==null) child.Dispose();
                Stop(); throw;
            }
        }

        internal void Stop()
        {
            try { StopChildren(); }
            finally { if (firewall!=null) firewall.Dispose(); firewall=null; }
        }
        internal void StopChildren()
        {
            try {
                if (process!=null && !process.HasExited) {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    process.WaitForExit(3000);
                }
            } finally {
                if (job!=null) job.Dispose();
                if (process!=null) process.Dispose();
                process=null; job=null; ActiveName=null;
                if (helper!=null) helper.Dispose(); helper=null;
            }
        }
        public void Dispose() { Stop(); }
    }
}
