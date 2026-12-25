using PulseXIV;
using Dalamud.Plugin;
using Dalamud.Plugin.Internal.Profiles;
var pi=new IDalamudPluginInterface();
var m=Dalamud.Service<ProfileManager>.Get();
var data=Metrics.Plugins(pi,Metrics.Enabled(false),out var warning);
if(warning!="" || data.Count!=3 || Math.Abs(data[0].Mean-0.2647)>0.001 || Math.Abs(data[0].Peak-37.0063)>0.001 || data[2].Allowed || !data[0].Allowed)throw new Exception("display "+warning);
if(!Metrics.Enabled(true)||Metrics.Updates().Single().Mean!=2)throw new Exception("framework");
var a=data[0].Key;
var first=m.AddNewProfile();
first.Name="Raid";
await first.AddOrUpdateAsync(a,"A",true,false);
Collection Get(Guid id)=>Metrics.Collections().Single(c=>c.Id==id);
async Task Reject(Edit e)
{
    try{await Metrics.Change(pi,e);}catch(InvalidOperationException){return;}
    throw new Exception("Unexpected write: "+e.Kind);
}
var saved=Get(first.Guid);
if(saved.Find(a)?.On!=true ||saved.Name!="Raid")throw new Exception("read");
var id=await Metrics.Change(pi,new(Op.Create,null,"RP"));
await Metrics.Change(pi,new(Op.Add,Get(id),"A",a));
await Metrics.Change(pi,new(Op.Toggle,Get(id),"A",a));
if(Get(id).Find(a)?.On!=false||Get(first.Guid).Find(a)?.On!=true)throw new Exception("shared toggle");
await Metrics.Change(pi,new(Op.Switch,Get(id)));
if(Get(id).On||Get(id).Find(a)?.On!=false)throw new Exception("profile state");
await Metrics.Change(pi,new(Op.Rename,Get(id),"Social"));
if(Get(id).Name!="Social")throw new Exception("rename");
await Reject(new(Op.Create,null,"social"));
await Reject(new(Op.Switch,Get(m.DefaultProfile.Guid)));
await Reject(new(Op.Add,Get(id),"PulseXIV",data[2].Key));
await Metrics.Change(pi,new(Op.Remove,Get(id),"A",a));
if(Get(m.DefaultProfile.Guid).Find(a)!=null||Get(first.Guid).Find(a)==null)throw new Exception("first removal");
first.Name="Savage";
await Reject(new(Op.Remove,saved,"A",a));
await Metrics.Change(pi,new(Op.Remove,Get(first.Guid),"A",a));
if(Get(m.DefaultProfile.Guid).Find(a)?.On!=true)throw new Exception("last removal");
await Metrics.Change(pi,new(Op.Add,Get(id),"A",a));
if(Get(m.DefaultProfile.Guid).Find(a)!=null || Get(id).On)throw new Exception("default transfer");
m.IsBusy=true;
await Reject(new(Op.Switch,Get(id)));
Console.WriteLine("OK metrics, native read, create, rename, shared plugin, toggle, switch, remove, default, duplicate, stale, busy, protection");

m.IsBusy=false;
var p1=data[0] with{Prefix="A",Mean=.2,Last=2,Framework=.8,Texture=100*Analysis.MiB};
var p2=data[1] with{Prefix="B"};
var framework=new List<Row>{new("A.Worker::Tick","a",true,.8,2,Last:1.55),new("Shared.Worker::Tick","s",true,.9,1,Last:.8)};
var combined=Analysis.Combine([p1,p2],framework,new(){[p1.Key]=100*Analysis.MiB},out var unmatched);
if(unmatched!=1||Math.Abs(Analysis.Total(combined[0])-1)>1e-8||combined[1].Framework!=-1)throw new Exception("Aggregation");
var ambiguous=Analysis.Combine([p1 with{Prefix="Shared"},p2 with{Prefix="Shared"}],framework,null,out var u);
if(u!=1 || ambiguous[1].Framework!=-1)throw new Exception("Ambiguous ownership");
if(Analysis.Candidates(combined,[p1 with {Texture=0},p2],0,true).Single().TextureChange!=100*Analysis.MiB)throw new Exception("Texture growth");
if(Analysis.Candidates(combined,combined,0,true).Length!=0)throw new Exception("False memory candidate");
if(Analysis.Candidates(combined,combined,25,false).Length!=1)throw new Exception("Frame candidate");
if(Analysis.Diff(-1,15)!=long.MinValue)throw new Exception("Missing resource");
var f=new Dalamud.Plugin.Services.IFramework();
using(var monitor=new PulseXIV.Monitor(pi,f))
{
    if(monitor.HitchLimit(60)!=25||monitor.HitchLimit(30)!=50)throw new Exception("Threshold");
    Metrics.SetEnabled(false,false);Metrics.SetEnabled(true,false);
    monitor.Start();
    if(!monitor.Running||!Metrics.Enabled(false)||!Metrics.Enabled(true))throw new Exception("Start failed");
    monitor.TextureOn();
    var tracker=Dalamud.Service<Dalamud.Interface.Textures.Internal.TextureManager>.Get();
    tracker.BlameTracker.Add(new {OwnerPlugins=new List<object>{new {EffectiveWorkingPluginId=p1.Key},new {EffectiveWorkingPluginId=p2.Key},new {EffectiveWorkingPluginId=p1.Key}},RawSpecs=new {EstimatedBytes=64L*Analysis.MiB}});
    var sizes=Metrics.Textures()!;
    if(sizes[p1.Key]!=32L*Analysis.MiB||sizes[p2.Key]!=32L*Analysis.MiB)throw new Exception("Shared texture attribution");
    if(!Metrics.TextureEnabled()||!monitor.OwnTexture)throw new Exception("Texture toggle");
    f.Raise();monitor.Tick(.016f,60);monitor.Mark();
    if(monitor.Latest==null||monitor.Before==null||monitor.Latest.Video!=123456789)throw new Exception("Resource sample");
    monitor.Stop();
    if(Metrics.Enabled(false)||Metrics.Enabled(true)||Metrics.TextureEnabled())throw new Exception("Restore");
    Metrics.SetEnabled(true,true);monitor.Start();monitor.Stop();
    if(!Metrics.Enabled(true))throw new Exception("Existing tracking must remain enabled");
}
Console.WriteLine("OK aggregation, ownership, correlation, thresholds, resource snapshot, comparison, tracking restoration");
namespace Dalamud{
 class Service<T> where T:new(){static T mgr=new();public static T Get()=>mgr;}
}
namespace Dalamud.Interface{class UiBuilder{public static bool DoStats{get;set;}=true;}}
namespace Dalamud.Game{class Framework{public static bool StatsEnabled{get;set;}=true;public static Dictionary<string,List<double>> StatsHistory{get;}=new(){{"ex",[1,3]}};}}
namespace Dalamud.Plugin{
 class LocalPlugin{
 public Guid EffectiveWorkingPluginId{get;}=Guid.NewGuid();
 static long Ticks(double ms)=>(long)(ms*System.Diagnostics.Stopwatch.Frequency/1000);
 public object DalamudInterface=>new {LocalUiBuilder=new {PluginDrawStatistics=new {AverageDrawTime=Ticks(.2647),MaxDrawTime=Ticks(37.0063),LastDrawTime=Ticks(.3)}}};
 public System.Reflection.Assembly Assembly=>typeof(LocalPlugin).Assembly;
 }
 class IExposedPlugin(string name){
 readonly LocalPlugin plugin=new();
 public string InternalName=>name;public string Name=>name;public bool IsDev=>false;public bool IsBanned=>false;public bool IsOutdated=>false;public bool IsDecommissioned=>false;public bool IsOrphaned=>false;public bool IsLoaded=>true;
 }
 class IDalamudPluginInterface{public IExposedPlugin[] InstalledPlugins{get;}=[new("A"),new("B"),new("PulseXIV")];}
}
namespace Dalamud.Plugin.Internal.Profiles{
 class Scope:IDisposable{public void Dispose(){}}
 class ProfileManager{
 public Profile DefaultProfile{get;}
 public List<Profile> Profiles{get;}=new();
 public bool IsBusy{get;set;}
 public ProfileManager(){DefaultProfile=AddNewProfile();DefaultProfile.IsDefaultProfile=true;}
 public IDisposable GetSyncScope()=>new Scope();
 public Profile AddNewProfile(){var p=new Profile(this);Profiles.Add(p);return p;}
 }
 record Item(Guid WorkingPluginId,string InternalName,bool IsEnabled);
 class Profile(ProfileManager m){
 public Guid Guid{get;}=Guid.NewGuid();
 public string Name{get;set;}="Default";
 public bool IsDefaultProfile{get;set;}
 public bool IsEnabled{get;set;}=true;
 public List<Item> Plugins{get;}=new();
 public IDisposable GetSyncScope()=>new Scope();
 public Task SetStateAsync(bool enabled,bool apply){IsEnabled=enabled;return Task.CompletedTask;}
 public Task AddOrUpdateAsync(Guid key,string name,bool on,bool apply){
 Plugins.RemoveAll(e=>e.WorkingPluginId==key);
 Plugins.Add(new(key,name,on));
 if(!IsDefaultProfile)m.DefaultProfile.Plugins.RemoveAll(e=>e.WorkingPluginId==key);
 return Task.CompletedTask;}
 public Task RemoveAsync(Guid key,bool apply,bool check){
 var entry=Plugins.Single(e=>e.WorkingPluginId==key);
 Plugins.Remove(entry);
 if(!m.Profiles.Any(p=>p.Plugins.Any(e=>e.WorkingPluginId==key)))
 m.DefaultProfile.Plugins.Add(entry with{IsEnabled=entry.IsEnabled&&IsEnabled});
 return Task.CompletedTask;}
 }
}

namespace Dalamud.Plugin.Services { class IFramework{
 public TimeSpan UpdateDelta=>TimeSpan.FromMilliseconds(16.67);
 public event Action<IFramework>? Update;
 public void Raise()=>Update?.Invoke(this);
}}
namespace Dalamud.Configuration.Internal {class DalamudConfiguration{public bool UseTexturePluginTracking{get;set;}}}
namespace Dalamud.Interface.Internal {class InterfaceManager{public (long,long)? GetD3dMemoryInfo()=>(123456789,999999999);}}
namespace Dalamud.Interface.Textures.Internal {class TextureManager{
 public System.Threading.Lock BlameTrackerLock{get;}=new();
 public List<object> BlameTracker{get;}=new();
}}
