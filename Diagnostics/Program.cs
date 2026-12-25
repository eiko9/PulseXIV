using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.EventPipe;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;
using System.Diagnostics.Tracing;
using System.Text.Json;

if(args.Length==1&&args[0]=="--workload")
{
    byte[][] items=new byte[128][];int i=0;
    var until=Environment.TickCount64+20000;
    while(Environment.TickCount64<until)
    {
        items[i++%items.Length]=new byte[12000];
        Thread.SpinWait(3000);
    }
    GC.KeepAlive(items);return;
}
try
{
    bool offline=args.Length==4&&args[0]=="--analyze";
    int pid=0,seconds=30;
    if(args.Length!=4||(!offline&&(!int.TryParse(args[0],out pid)||pid<=0||
       !int.TryParse(args[1],out seconds)||seconds<2||seconds>30)))
        throw new ArgumentException("Expected PID, 2–30 seconds, plugin mapping JSON and private directory.");
    var map=new Dictionary<string,string>(JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(args[2]))??new(),StringComparer.OrdinalIgnoreCase);
    var directory=Path.GetFullPath(args[3]);
    var path=offline?args[1]:Path.Combine(directory,"capture.nettrace");
    var etlx=Path.Combine(directory,"capture.etlx");
    if(!offline)
    {
    var client=new DiagnosticsClient(pid);
    var providers=new[]{
        new EventPipeProvider("Microsoft-DotNETCore-SampleProfiler",EventLevel.Informational),
        new EventPipeProvider("Microsoft-Windows-DotNETRuntime",EventLevel.Verbose,
            (long)(ClrTraceEventParser.Keywords.GC|ClrTraceEventParser.Keywords.Loader|ClrTraceEventParser.Keywords.Jit))};
    using(var session=client.StartEventPipeSession(providers,requestRundown:true,circularBufferMB:32))
    {
        await using var file=File.Create(path);
        var capture=Task.Run(async ()=>{
            var buffer=new byte[64*1024];int read;
            while((read=await session.EventStream.ReadAsync(buffer))>0)
            {
                if(file.Length+read>128L*1024*1024)throw new IOException("Trace exceeds 128 MiB limit.");
                await file.WriteAsync(buffer.AsMemory(0,read));
            }
        });
        var delay=Task.Delay(TimeSpan.FromSeconds(seconds));
        await Task.WhenAny(delay,capture);
        session.Stop();
        await capture;
    }
    }
    TraceLog.CreateFromEventPipeDataFile(path,etlx);
    using var log=new TraceLog(etlx);
    var source=log.Events.GetSource();
    var totals=new Dictionary<string,(long Samples,long Allocations,long Ticks,long TypeBytes,long TypeTicks)>();
    string? PrefixOwner(string? value)
    {
        if(string.IsNullOrEmpty(value))return null;
        string? found=null;int length=0;bool ambiguous=false;
        foreach(var pair in map)
        {
            if(!value.StartsWith(pair.Key+".",StringComparison.Ordinal) &&
               !value.StartsWith(pair.Key+"::",StringComparison.Ordinal))continue;
            if(pair.Key.Length>length){found=pair.Value;length=pair.Key.Length;ambiguous=false;}
            else if(pair.Key.Length==length&&found!=pair.Value)ambiguous=true;
        }
        return ambiguous?null:found;
    }
    string? Owner(TraceEvent ev)
    {
        var stack=ev.CallStack();
        for(int hops=0;stack!=null&&hops<256;hops++,stack=stack.Caller)
        {
            var name=stack.CodeAddress.ModuleName;
            if(name!=null&&map.TryGetValue(name,out var id))return id;
            if(!string.IsNullOrEmpty(name)&&name!="ManagedModule")continue;
            // EventPipe can report ManagedModule without DLL identity. Use a unique prefix as a fallback.
            var inferred=PrefixOwner(stack.CodeAddress.FullMethodName);
            if(inferred!=null)return inferred;
        }
        return null;
    }
    long allSamples=0,allBytes=0,allTicks=0;
    source.Clr.GCAllocationTick+=e=>{
        long bytes=Math.Max(0,e.AllocationAmount64);allBytes+=bytes;allTicks++;
        var name=Owner(e);
        if(name!=null)
        {
            var t=totals.GetValueOrDefault(name);
            totals[name]=(t.Samples,t.Allocations+bytes,t.Ticks+1,t.TypeBytes,t.TypeTicks);
        }
        else if(PrefixOwner(e.TypeName) is string typeOwner)
        {
            // A type namespace is an indication of the allocated object, not the caller.
            var t=totals.GetValueOrDefault(typeOwner);
            totals[typeOwner]=(t.Samples,t.Allocations,t.Ticks,t.TypeBytes+bytes,t.TypeTicks+1);
        }
    };
    var sampler=new SampleProfilerTraceEventParser(source);
    sampler.ThreadSample+=e=>{
        allSamples++;
        var name=Owner(e);if(name==null)return;
        var t=totals.GetValueOrDefault(name);totals[name]=(t.Samples+1,t.Allocations,t.Ticks,t.TypeBytes,t.TypeTicks);
    };
    source.Process();
    var result=new {Seconds=seconds,TotalSamples=allSamples,TotalAllocationBytes=allBytes,TotalAllocationTicks=allTicks,
        Rows=totals.Select(t=>new {Name=t.Key,Samples=t.Value.Samples,AllocationBytes=t.Value.Allocations,AllocationTicks=t.Value.Ticks,TypeBytes=t.Value.TypeBytes,TypeTicks=t.Value.TypeTicks}).ToArray()};
    File.WriteAllText(Path.Combine(directory,"result.json"),JsonSerializer.Serialize(result));
    Console.WriteLine(JsonSerializer.Serialize(result));
}
catch(Exception e)
{
    Console.Error.WriteLine(e.GetBaseException().Message);
    Environment.ExitCode=1;
}
