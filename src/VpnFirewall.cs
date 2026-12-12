using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ZapretDesktop
{
    // Private, session-scoped WFP sublayer. Soft permits only affect our own block.
    // No persistent firewall rules or changes to the user's existing firewall.
    internal sealed class VpnFirewall : IDisposable
    {
        const string Library="fwpuclnt.dll";
        IntPtr engine;
        readonly Guid group=Guid.NewGuid();
        static readonly Guid[] Layers={
            new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"),new Guid("4a72393b-319f-44bc-84c3-ba54dc3bb6b4")
        };
        static readonly Guid Interface=new Guid("4cd62a49-59c3-4969-b7f3-bda5d32890a4");
        static readonly Guid Flags=new Guid("632ce23b-5167-435c-86d7-e903684a8a0c");
        static readonly Guid App=new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971");

        [StructLayout(LayoutKind.Sequential)] struct Session {
            public Guid Key; public IntPtr Name,Description; public uint Flags,Timeout,Pid; public IntPtr Sid,Username; public int Kernel;
        }
        [StructLayout(LayoutKind.Sequential)] struct Sublayer {
            public Guid Key; public IntPtr Name,Description; public uint Flags; public IntPtr Provider; public uint DataSize; public IntPtr Data; public ushort Weight;
        }
        [StructLayout(LayoutKind.Sequential)] struct Value { public uint Type; public IntPtr Data; }
        [StructLayout(LayoutKind.Sequential)] struct Condition { public Guid Key; public uint Match; public Value Value; }
        [StructLayout(LayoutKind.Sequential)] struct Filter {
            public Guid Key; public IntPtr Name,Description; public uint Flags; public IntPtr Provider; public uint DataSize; public IntPtr Data;
            public Guid Layer,Group; public Value Weight; public uint Count; public IntPtr Conditions; public uint Action; public Guid ActionKey;
            public ulong Context,Padding; public IntPtr Reserved; public ulong Id; public Value Effective;
        }
        [DllImport(Library)] static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr identity,ref Session session,out IntPtr engine);
        [DllImport(Library)] static extern uint FwpmEngineClose0(IntPtr engine);
        [DllImport(Library)] static extern uint FwpmSubLayerAdd0(IntPtr engine,ref Sublayer sublayer,IntPtr sd);
        [DllImport(Library)] static extern uint FwpmTransactionBegin0(IntPtr engine,uint flags);
        [DllImport(Library)] static extern uint FwpmTransactionCommit0(IntPtr engine);
        [DllImport(Library)] static extern uint FwpmTransactionAbort0(IntPtr engine);
        [DllImport(Library)] static extern uint FwpmFilterAdd0(IntPtr engine,ref Filter filter,IntPtr sd,out ulong id);
        [DllImport(Library,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint FwpmGetAppIdFromFileName0(string path,out IntPtr id);
        [DllImport(Library)] static extern void FwpmFreeMemory0(ref IntPtr ptr);
        [DllImport("iphlpapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint ConvertInterfaceAliasToLuid(string name,out ulong luid);

        static void Check(uint code)
        {
            if (code!=0) throw new InvalidOperationException("Не удалось включить Kill Switch (0x"+code.ToString("X8")+"). Проверь службу BFE и адаптер ZapretVPN. VPN остановлен.");
        }
        internal static void VerifyLayout()
        {
            if (IntPtr.Size!=8 || Marshal.SizeOf(typeof(Filter))!=200 || Marshal.SizeOf(typeof(Condition))!=40 ||
                Marshal.OffsetOf(typeof(Filter),"Action").ToInt32()!=128 || Marshal.SizeOf(typeof(Session))!=72)
                throw new InvalidDataException("Для Kill Switch нужна Windows x64.");
        }
        internal static VpnFirewall Enable(string path)
        {
            VerifyLayout();
            ulong luid; Check(ConvertInterfaceAliasToLuid("ZapretVPN",out luid));
            var guard=new VpnFirewall();
            IntPtr name=Marshal.StringToHGlobalUni("Zapret Desktop VPN"), app=IntPtr.Zero, link=Marshal.AllocHGlobal(8);
            try {
                Marshal.WriteInt64(link,unchecked((long)luid));
                Check(FwpmGetAppIdFromFileName0(path,out app));
                var session=new Session { Flags=1,Name=name,Timeout=3000 }; // FWPM_SESSION_FLAG_DYNAMIC
                Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,ref session,out guard.engine));
                Check(FwpmTransactionBegin0(guard.engine,0));
                try {
                    var sub=new Sublayer { Key=guard.group,Name=name,Weight=100 };
                    Check(FwpmSubLayerAdd0(guard.engine,ref sub,IntPtr.Zero));
                    foreach (var layer in Layers) {
                        guard.Add(layer,name,Interface,4,link,3);
                        guard.Add(layer,name,Flags,3,new IntPtr(1),2); // loopback
                        guard.Add(layer,name,App,12,app,1);
                        guard.Add(layer,name,Guid.Empty,0,IntPtr.Zero,0);
                    }
                    Check(FwpmTransactionCommit0(guard.engine));
                } catch { FwpmTransactionAbort0(guard.engine); throw; }
                return guard;
            } catch { guard.Dispose(); throw; }
            finally {
                if (app!=IntPtr.Zero) FwpmFreeMemory0(ref app);
                Marshal.FreeHGlobal(link); Marshal.FreeHGlobal(name);
            }
        }
        void Add(Guid layer,IntPtr name,Guid key,uint type,IntPtr data,int priority)
        {
            var cond=new Condition { Key=key,Match=key==Flags ? 6u : 0u,Value=new Value { Type=type,Data=data } };
            var filter=new Filter { Name=name,Layer=layer,Group=group,Action=priority==0 ? 0x1001u : 0x1002u,
                Weight=new Value { Type=1,Data=new IntPtr(priority) } };
            if (priority>0) {
                filter.Count=1; filter.Conditions=Marshal.AllocHGlobal(Marshal.SizeOf(cond));
                Marshal.StructureToPtr(cond,filter.Conditions,false);
            }
            try { ulong id; Check(FwpmFilterAdd0(engine,ref filter,IntPtr.Zero,out id)); }
            finally { if (filter.Conditions!=IntPtr.Zero) Marshal.FreeHGlobal(filter.Conditions); }
        }
        public void Dispose()
        {
            if (engine!=IntPtr.Zero) { FwpmEngineClose0(engine); engine=IntPtr.Zero; }
        }
    }
}
