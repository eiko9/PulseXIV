using PulseXIV;
using Dalamud.Plugin;
using Dalamud.Plugin.Internal.Profiles;
var pi=new IDalamudPluginInterface();
var m=Dalamud.Service<ProfileManager>.Get();
var data=Metrics.Plugins(pi,Metrics.Enabled(false),out var warning);
if(warning!="" || data.Count!=3 || data[0].Mean!=0.2647 || data[0].Peak!=37.0063 || data[2].Allowed || !data[0].Allowed)throw new Exception("display "+warning);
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
namespace Dalamud{
 class Service<T> where T:new(){static T mgr=new();public static T Get()=>mgr;}
}
namespace Dalamud.Interface{class UiBuilder{public static bool DoStats=>true;}}
namespace Dalamud.Game{class Framework{public static bool StatsEnabled=>true;public static Dictionary<string,List<double>> StatsHistory=>new(){{"ex",[1,3]}};}}
namespace Dalamud.Plugin{
 class LocalPlugin{
 public Guid EffectiveWorkingPluginId{get;}=Guid.NewGuid();
 public object DalamudInterface=>new {LocalUiBuilder=new {PluginDrawStatistics=new {AverageDrawTime=2647,MaxDrawTime=370063}}};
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
