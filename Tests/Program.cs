using PulseXIV;
using Dalamud.Plugin;
using Dalamud.Plugin.Internal.Profiles;
var pi=new IDalamudPluginInterface();
var m=Dalamud.Service<ProfileManager>.Get();
var data=Metrics.Plugins(pi,Metrics.Enabled(false),out var warning);
if(warning!="" || data.Count!=3 || data[0].Mean!=0.2647 || data[0].Peak!=37.0063 || data[2].Allowed || !data[0].Allowed)throw new Exception("display "+warning);
if(!Metrics.Enabled(true)||Metrics.Updates().Single().Mean!=2)throw new Exception("framework");
await Metrics.Apply(pi,["A","B"],false);
if(m.DefaultProfile.Values.Count!=2 || m.DefaultProfile.Values.Values.Any(x=>x)||m.Applied!=1)throw new Exception("group");
await Metrics.Apply(pi,["B"],true);
if(m.DefaultProfile.Values.Values.Count(x=>x)!=1 || m.Applied!=2)throw new Exception("single");
try{await Metrics.Apply(pi,["A","PulseXIV"],true);throw new Exception("protection");}catch(InvalidOperationException){}
m.IsBusy=true;
try{await Metrics.Apply(pi,["A"],true);throw new Exception("busy");}catch(InvalidOperationException){}
if(m.Applied!=2)throw new Exception("side effect");
Console.WriteLine("OK draw / framework / group / single / protection / busy");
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
 class ProfileManager{
 public Profile DefaultProfile{get;}=new();public bool IsBusy{get;set;}public bool IsInDefaultProfile(Guid g)=>true;
 public int Applied;public Task ApplyAllWantStatesAsync(string reason){Applied++;return Task.CompletedTask;}
 }
 class Profile{public Dictionary<Guid,bool> Values=new();public Task AddOrUpdateAsync(Guid id,string name,bool value,bool apply){Values[id]=value;return Task.CompletedTask;}}
}
