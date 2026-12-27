using System;
using System.Net;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Match both halves of a Telegram Desktop -> this relay TCP connection.
// A running listener, a link click and the built-in speed test are not evidence of activation.
static class TelegramStatus {
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sorted,int family,int tableClass,uint reserved);
    const int AF_INET=2,OwnerPidConnections=4,Established=5,RowBytes=24;
    const int Loopback=0x0100007f;
    static int ReadPort(IntPtr row,int offset) {
        return (ushort)IPAddress.NetworkToHostOrder(Marshal.ReadInt16(row,offset));
    }
    static bool Telegram(int pid) {
        try {
            using(var p=Process.GetProcessById(pid))
                return p.ProcessName.Equals("Telegram",StringComparison.OrdinalIgnoreCase);
        } catch {return false;}
    }
    // Returns the ephemeral ports of matched clients. null means the OS query failed.
    internal static HashSet<int> Read(int owner,int port,int upstreamPort,HashSet<int> forwarded=null) {
        var matches=new HashSet<int>();
        if(owner<=0 || port<=0)return matches;
        int size=0;
        try {
            GetExtendedTcpTable(IntPtr.Zero,ref size,false,AF_INET,OwnerPidConnections,0);
            for(int pass=0;pass<3 && size>=4 && size<32*1024*1024;pass++) {
                int capacity=size+1024;
                var ptr=Marshal.AllocHGlobal(capacity);
                try {
                    size=capacity;
                    uint result=GetExtendedTcpTable(ptr,ref size,false,AF_INET,OwnerPidConnections,0);
                    if(result==122)continue;
                    if(result!=0)return null;
                    int count=Marshal.ReadInt32(ptr);
                    if(count<0 || count>(capacity-4)/RowBytes)return null;
                    var accepted=new HashSet<int>();
                    var clients=new Dictionary<int,int>();
                    bool upstream=false;
                    for(int i=0;i<count;i++) {
                        var row=IntPtr.Add(ptr,4+i*RowBytes);
                        if(Marshal.ReadInt32(row,0)!=Established)continue;
                        int pid=Marshal.ReadInt32(row,20);
                        int remote=ReadPort(row,16);
                        if(Marshal.ReadInt32(row,12)!=Loopback || Marshal.ReadInt32(row,4)!=Loopback) {
                            if(pid==owner && remote==upstreamPort)upstream=true;
                            continue;
                        }
                        int local=ReadPort(row,8);
                        if(pid==owner && local==port)accepted.Add(remote);
                        if(remote==port && pid!=owner)clients[local]=pid;
                    }
                    if(forwarded!=null)accepted.IntersectWith(forwarded);
                    else if(!upstream)return matches;
                    var checkedPids=new Dictionary<int,bool>();
                    foreach(int clientPort in accepted) {
                        int pid;bool ok;
                        if(!clients.TryGetValue(clientPort,out pid))continue;
                        if(!checkedPids.TryGetValue(pid,out ok))checkedPids[pid]=ok=Telegram(pid);
                        if(ok)matches.Add(clientPort);
                    }
                    return matches;
                } finally {Marshal.FreeHGlobal(ptr);}
            }
        } catch {return null;}
        return null;
    }
}
