using System.Diagnostics;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace PulseXIV;

internal sealed record Resources(DateTime Time, double FrameMs, double Fps, double Cpu, long Working, long Video,
    long ProcessMemory, long Resident, double AllocMiBs, long ManagedCollections);
internal sealed record Suspect(string Name,double CallbackMs,long TextureChange,string Evidence);
internal sealed record Incident(DateTime Time,string Kind,double FrameMs,long WDelta,long VDelta,Suspect[] Suspects);
internal sealed record Baseline(Resources Sample,string[] Active);
internal static class Analysis
{
    internal const long MiB=1024*1024;
    internal static bool Matches(string method,string prefix)=>!string.IsNullOrWhiteSpace(prefix)&&
        (method.StartsWith(prefix+".",StringComparison.Ordinal) || method.StartsWith(prefix+"::",StringComparison.Ordinal));
    internal static List<Row> Combine(List<Row> plugins,List<Row> methods,Dictionary<Guid,long>? textures,out int unmatched)
    {
        var sums=new Dictionary<Guid,(double Mean,double Last)>();
        unmatched=0;
        foreach(var m in methods)
        {
            // Assembly/simple-name prefixes are heuristic. Ambiguous and shared libraries stay unattributed.
            Row? owner=null; int best=0; bool ambiguous=false;
            foreach(var p in plugins)
            {
                if(!p.Active || p.Key==Guid.Empty)continue;
                int len=Matches(m.Name,p.Prefix)?p.Prefix.Length:0;
                if(Matches(m.Name,p.Id))len=Math.Max(len,p.Id.Length);
                if(len==0)continue;
                if(len>best){owner=p;best=len;ambiguous=false;}
                else if(len==best)ambiguous=true;
            }
            if(owner==null||ambiguous){unmatched++;continue;}
            var v=sums.GetValueOrDefault(owner.Key);
            sums[owner.Key]=(v.Mean+Math.Max(0,m.Mean),v.Last+Math.Max(0,m.Last));
        }
        return plugins.Select(p=>{
            bool found=sums.TryGetValue(p.Key,out var fw);
            return p with{Framework=found?fw.Mean:-1,FrameworkLast=found?fw.Last:-1,
                Texture=textures==null||p.Key==Guid.Empty?-1:textures.GetValueOrDefault(p.Key)};
        }).ToList();
    }
    internal static double Total(Row p)=>p.Mean<0&&p.Framework<0?-1:Math.Max(p.Mean,0)+Math.Max(p.Framework,0);
    internal static long Diff(long a,long b)=>a<0||b<0?long.MinValue:a-b;
    internal static Suspect[] Candidates(List<Row> plugins,List<Row> prior,double frame,bool memory)
    {
        var old=prior.Where(p=>p.Key!=Guid.Empty).GroupBy(p=>p.Key).ToDictionary(g=>g.Key,g=>g.First());
        var output=new List<Suspect>();
        foreach(var p in plugins)
        {
            if(!p.Active || p.Id=="PulseXIV")continue;
            double last=Math.Max(0,p.Last)+Math.Max(0,p.FrameworkLast);
            double avg=Math.Max(0,Total(p));
            long texture=0;
            bool newLoad=false;double activityChange=0;
            if(old.TryGetValue(p.Key,out var prev))
            {
                var delta=Diff(p.Texture,prev.Texture);
                if(delta!=long.MinValue)texture=Math.Max(0,delta);
                newLoad=!prev.Active;activityChange=Math.Max(0,avg-Math.Max(0,Total(prev)));
            }
            bool timing=frame>0&&last>=Math.Max(0.75,frame*.08)&&last>Math.Max(avg*1.35,avg+.25);
            bool memoryEvidence=memory&&(texture>=8*MiB||newLoad||activityChange>=0.5);
            if(timing||memoryEvidence)
                output.Add(new(p.Name,last,texture,string.Join(" + ",new[]{timing?"callback récent élevé":"",texture>=8*MiB&&memory?"textures en hausse":"",newLoad&&memory?"chargement observé":"",memory&&activityChange>=0.5?"activité en hausse (indice faible)":""}.Where(x=>x!=""))));
        }
        return output.OrderByDescending(x=>memory?x.TextureChange:0).ThenByDescending(x=>x.CallbackMs).Take(5).ToArray();
    }
}

internal sealed class Monitor : IDisposable
{
    readonly IDalamudPluginInterface pi;
    readonly IFramework framework;
    volatile bool running;
    volatile int targetFps=60, fastFramework;
    int requestFramework, resetFramework;
    long frameworkNext,lastFrameworkTick;
    sealed record FrameworkSample(List<Row> Rows,long Time);
    FrameworkSample? frameworkSample;
    string? frameworkWarning;
    readonly Process process=Process.GetCurrentProcess();
    readonly Queue<Resources> history=new();
    readonly Queue<Incident> incidents=new();
    readonly double[] frameRing=new double[120];
    int frameIndex,frameCount; double frameSum;
    long nextTime,nextResource,nextTexture,started,lastFrameTick,lastFreeze,lastGrowth;
    bool ownsDraw,ownsFramework,ownsTexture;
    TimeSpan previousCpu; long previousAllocation,processTick;
    List<Row> plugins=new(), methods=new(), lastResourcePlugins=new(), growthPlugins=new();
    Dictionary<Guid,long>? textures;
    Resources? growthBase;
    public Resources? Latest{get;private set;}
    public Baseline? Before{get;private set;}
    public IReadOnlyCollection<Resources> History=>history;
    public IReadOnlyCollection<Incident> Incidents=>incidents;
    public List<Row> Rows=>plugins;
    public bool TextureAvailable=>textures!=null;
    public bool OwnTexture=>ownsTexture;
    public List<Row> Methods=>methods;
    public int Unmatched{get;private set;}
    public bool Running=>running;
    public long DiagnosticUntil{get;private set;}
    public bool Diagnostic=>Environment.TickCount64<DiagnosticUntil;
    public string Notice{get;private set;}="";
    public double Frame{get;private set;}
    public double Fps=>frameCount==0?0:1000/(frameSum/frameCount);
    public double OwnMs{get;private set;}
    public long DiagnosticRemaining=>Math.Max(0,DiagnosticUntil-Environment.TickCount64);
    public double HitchLimit(int fps)=>Math.Max(25,1500d/fps);
    public int SlowImages{get;private set;}
    public Monitor(IDalamudPluginInterface pi,IFramework framework){this.pi=pi;this.framework=framework;}
    void FrameworkUpdate(IFramework f)
    {
        if(!running)return;
        long now=Environment.TickCount64;
        bool reset=Interlocked.Exchange(ref resetFramework,0)!=0;
        bool requested=Interlocked.Exchange(ref requestFramework,0)!=0;
        bool slow=f.UpdateDelta.TotalMilliseconds>=HitchLimit(targetFps);
        if(!reset&&!requested&&now<frameworkNext&&(!slow||now-lastFrameworkTick<500))return;
        lastFrameworkTick=now;frameworkNext=now+(fastFramework!=0?250:1000);
        try
        {
            if(reset)Metrics.ResetFramework();
            var data=Metrics.Enabled(true)?Metrics.Updates():new();
            Volatile.Write(ref frameworkSample,new FrameworkSample(data,now));Volatile.Write(ref frameworkWarning,null);
        }
        catch(Exception e){Volatile.Write(ref frameworkSample,null);Volatile.Write(ref frameworkWarning,e.GetBaseException().Message);}
    }
    public void ResetNative()
    {
        if(!running)return;
        try{Metrics.ResetDraw(pi);Reset();Interlocked.Exchange(ref resetFramework,1);}
        catch(Exception e){Notice=e.GetBaseException().Message;}
    }

    public void Start()
    {
        if(Running)return;
        Notice="";
        try{
            if(!Metrics.Enabled(false)){Metrics.SetEnabled(false,true);ownsDraw=true;}
            if(!Metrics.Enabled(true)){Metrics.SetEnabled(true,true);ownsFramework=true;}
            Reset();running=true;framework.Update+=FrameworkUpdate;
        }catch(Exception e){Notice=e.GetBaseException().Message;Stop();}
    }
    public void Stop()
    {
        running=false;framework.Update-=FrameworkUpdate;DiagnosticUntil=0;fastFramework=0;
        try{if(ownsDraw)Metrics.SetEnabled(false,false);}catch{}
        try{if(ownsFramework)Metrics.SetEnabled(true,false);}catch{}
        try{if(ownsTexture)Metrics.SetTextureEnabled(false);}catch{}
        ownsDraw=ownsFramework=ownsTexture=false;Interlocked.Exchange(ref resetFramework,0);Interlocked.Exchange(ref requestFramework,0);
    }
    public void TextureOn()
    {
        if(!Running)return;
        try{if(!Metrics.TextureEnabled()){Metrics.SetTextureEnabled(true);ownsTexture=true;Notice="Suivi des nouvelles textures activé pour cette session.";nextTexture=0;}}catch(Exception e){Notice=e.GetBaseException().Message;}
    }
    public void TextureOff()
    {
        try{if(ownsTexture){Metrics.SetTextureEnabled(false);ownsTexture=false;textures=null;nextTime=0;}}
        catch(Exception e){Notice=e.GetBaseException().Message;}
    }
    public void Diagnose(){if(Running){DiagnosticUntil=Environment.TickCount64+30000;nextTime=0;}}
    public void EndDiagnostic()=>DiagnosticUntil=0;
    public void Reset()
    {
        history.Clear();incidents.Clear();Latest=null;Before=null;growthBase=null;
        plugins.Clear();methods.Clear();lastResourcePlugins=[];growthPlugins=[];
        frameIndex=frameCount=0;frameSum=0;Frame=0;OwnMs=0;Unmatched=0;SlowImages=0;textures=null;
        nextTime=nextResource=nextTexture=lastFrameTick=lastFreeze=lastGrowth=processTick=0;
        started=Environment.TickCount64;Volatile.Write(ref frameworkSample,null);Interlocked.Exchange(ref requestFramework,1);
    }
    public void Mark()
    {
        if(history.Count==0)return;
        Before=new(Smoothed()!,plugins.Where(x=>x.Active).Select(x=>x.Name).Order().ToArray());
    }
    public Resources? Smoothed()
    {
        if(history.Count==0)return null;
        var a=history.TakeLast(10).ToArray();var last=a[^1];
        long AvgLong(Func<Resources,long> f){var seq=a.Select(f).Where(x=>x>=0).ToArray();return seq.Length==0?-1:(long)seq.Average();}
        return last with{Working=AvgLong(x=>x.Working),Video=AvgLong(x=>x.Video),ProcessMemory=AvgLong(x=>x.ProcessMemory),Resident=AvgLong(x=>x.Resident),
            FrameMs=a.Average(x=>x.FrameMs),Fps=a.Average(x=>x.Fps),Cpu=a.Where(x=>x.Cpu>=0).Select(x=>x.Cpu).DefaultIfEmpty(-1).Average(),AllocMiBs=a.Average(x=>x.AllocMiBs)};
    }
    public void ClearMark()=>Before=null;
    public void Tick(float dt,int target)
    {
        if(!Running)return;
        long start=Stopwatch.GetTimestamp();
        try
        {
            long now=Environment.TickCount64;
            targetFps=target;fastFramework=Diagnostic?1:0;
            bool continuous=lastFrameTick!=0 && now-lastFrameTick<2500;
            lastFrameTick=now;
            double ms=dt*1000d;double recent=frameCount<30?0:frameSum/frameCount;
            if(!continuous||!double.IsFinite(ms)||ms<=0||ms>2500)
            {
                frameIndex=frameCount=0;frameSum=0;Frame=0;
                ms=0;
            }
            else
            {
                Frame=ms;
                if(frameCount==frameRing.Length)frameSum-=frameRing[frameIndex];else frameCount++;
                frameRing[frameIndex]=ms;frameSum+=ms;frameIndex=(frameIndex+1)%frameRing.Length;
            }
            bool slow=continuous&&ms>=Math.Max(HitchLimit(target),recent*1.5)&&now-started>=3000;
            if(slow)SlowImages++;
            bool freeze=slow&&now-lastFreeze>=500;
            bool resource=now>=nextResource;
            bool collect=now>=nextTime || freeze || resource;
            if(!collect)return;
            if(freeze)Interlocked.Exchange(ref requestFramework,1);
            if(now>=nextTexture)
            {
                nextTexture=now+(Diagnostic?1000:2000);
                try{textures=Metrics.Textures();}catch{textures=null;}
            }
            List<Row> prior=plugins;
            try
            {
                var p=Metrics.Plugins(pi,Metrics.Enabled(false),out var warn);
                var snapshot=Volatile.Read(ref frameworkSample);
                methods=snapshot?.Rows??[];
                // Never use an older Framework last value as evidence for this frame.
                var forCombine=freeze&&(snapshot==null||now-snapshot.Time>300)
                    ? methods.Select(x=>x with{Last=-1}).ToList():methods;
                plugins=Analysis.Combine(p,forCombine,textures,out int unknown);
                Unmatched=unknown;Notice=warn+(Volatile.Read(ref frameworkWarning) is string w?" Framework : "+w:"");
                nextTime=now+(Diagnostic?250:1000);
            }
            catch(Exception e){Notice="Échantillon indisponible : "+e.GetBaseException().Message;plugins=[];methods=[];nextTime=now+1000;}
            if(freeze)
            {
                lastFreeze=now;
                var w=Latest==null?long.MinValue:Analysis.Diff(GC.GetTotalMemory(false),Latest.Working);
                Add(new(DateTime.Now,"Image lente",ms,w,long.MinValue,Analysis.Candidates(plugins,prior,ms,false)));
            }
            if(!resource)return;
            nextResource=now+1000;
            SampleResources(now);
        }
        finally{var elapsed=Stopwatch.GetElapsedTime(start).TotalMilliseconds;OwnMs=Math.Max(elapsed,OwnMs*.995);}
    }
    void SampleResources(long now)
    {
        double cpu=-1, alloc=0; long proc=-1, resident=-1, video=-1;
        try
        {
            process.Refresh();proc=process.PrivateMemorySize64;resident=process.WorkingSet64;
            var cpuTime=process.TotalProcessorTime;
            if(processTick!=0&&now>processTick)
                cpu=Math.Clamp((cpuTime-previousCpu).TotalMilliseconds/((now-processTick)*Environment.ProcessorCount)*100,0,100);
            previousCpu=cpuTime;
        }catch{}
        long allocated=GC.GetTotalAllocatedBytes(false);
        if(processTick!=0&&now>processTick)alloc=Math.Max(0,allocated-previousAllocation)/(double)Analysis.MiB*1000/(now-processTick);
        previousAllocation=allocated;processTick=now;
        try{video=Metrics.VideoBytes();}catch{}
        var sample=new Resources(DateTime.Now,Frame,Fps,cpu,GC.GetTotalMemory(false),video,proc,resident,alloc,
            GC.CollectionCount(0)+GC.CollectionCount(1)+GC.CollectionCount(2));
        if(Latest!=null)
        {
            long w=Analysis.Diff(sample.Working,Latest.Working),v=Analysis.Diff(sample.Video,Latest.Video);
            if(now-started>3000&&(w>=64*Analysis.MiB||v>=64*Analysis.MiB))
                Add(new(sample.Time,"Hausse mémoire (1 s)",Frame,w,v,Analysis.Candidates(plugins,lastResourcePlugins,0,true)));
        }
        if(growthBase==null){growthBase=sample;growthPlugins=plugins;}
        else if((sample.Time-growthBase.Time).TotalSeconds>=30)
        {
            long w=Analysis.Diff(sample.Working,growthBase.Working),v=Analysis.Diff(sample.Video,growthBase.Video);
            if((w>=64*Analysis.MiB||v>=64*Analysis.MiB)&&now-lastGrowth>=30000)
            {lastGrowth=now;Add(new(sample.Time,"Hausse mémoire (30 s)",Frame,w,v,Analysis.Candidates(plugins,growthPlugins,0,true)));}
            growthBase=sample;growthPlugins=plugins;
        }
        Latest=sample;lastResourcePlugins=plugins;
        history.Enqueue(sample);while(history.Count>300)history.Dequeue();
    }
    void Add(Incident e){incidents.Enqueue(e);while(incidents.Count>150)incidents.Dequeue();}
    public void Dispose(){Stop();process.Dispose();}
}
