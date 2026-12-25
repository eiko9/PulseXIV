using System.Reflection;
using System.Diagnostics;
using System.Collections;
using System.Collections.Concurrent;
using Dalamud.Plugin;

namespace PulseXIV;

internal record Row(string Name, string Id, bool Active, double Mean, double Peak, bool Allowed=false, Guid Key=default, double Last=-1, double Framework=-1, double FrameworkLast=-1, long Texture=-1, string Prefix="");

internal static class Metrics
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly ConcurrentDictionary<string,Type> Types=new();
    static readonly ConcurrentDictionary<(Type,string),PropertyInfo> Properties=new();
    static readonly ConcurrentDictionary<(Type,string,int),MethodInfo> Methods=new();
    static readonly ConcurrentDictionary<Type,FieldInfo> LocalFields=new();
    static Type Api(string name) => Types.GetOrAdd(name,n=>typeof(IDalamudPluginInterface).Assembly.GetType("Dalamud."+n,true)!);
    static PropertyInfo Property(Type type,string name)=>Properties.GetOrAdd((type,name),k=>k.Item1.GetProperty(k.Item2,Flags)??throw new MissingMemberException(k.Item1.Name,k.Item2));
    static object Service(string type)=>Call(Api("Service`1").MakeGenericType(Api(type)),"Get");
    static double Milliseconds(object? ticks)
    {
        double n=Convert.ToDouble(ticks);
        return n<0?-1:n*1000d/Stopwatch.Frequency;
    }
    static object? Read(object obj, string name)
    {
        var t = obj as Type ?? obj.GetType();
        var p = Property(t,name);
        return p.GetValue(obj is Type ? null : obj);
    }
    static object Call(object obj, string name, params object[] args)
    {
        var t = obj as Type ?? obj.GetType();
        var m = Methods.GetOrAdd((t,name,args.Length),k=>k.Item1.GetMethods(Flags).Single(x=>x.Name==k.Item2 && x.GetParameters().Length==k.Item3));
        return m.Invoke(obj is Type ? null : obj,args) ?? throw new InvalidOperationException(name);
    }
    static object Local(IExposedPlugin p)
    {
        var field = LocalFields.GetOrAdd(p.GetType(),t=>t.GetFields(Flags).Single(f=>f.FieldType.Name=="LocalPlugin"));
        return field.GetValue(p) ?? throw new InvalidOperationException(p.Name);
    }
    static Guid Key(IExposedPlugin p) => (Guid)Read(Local(p),"EffectiveWorkingPluginId")!;
    static object Manager() => Call(Api("Service`1").MakeGenericType(Api("Plugin.Internal.Profiles.ProfileManager")),"Get");
    static bool Safe(IExposedPlugin p) => p.InternalName!="PulseXIV" && !p.IsDev && !p.IsBanned && !p.IsOutdated && !p.IsDecommissioned && !p.IsOrphaned;
    public static bool Enabled(bool updates) => (bool)(updates ? Read(Api("Game.Framework"),"StatsEnabled") : Read(Api("Interface.UiBuilder"),"DoStats"))!;
    public static void ResetFramework()=>
        ((Dictionary<string,List<double>>)Read(Api("Game.Framework"),"StatsHistory")!).Clear();
    public static void ResetDraw(IDalamudPluginInterface pi)
    {
        foreach(var p in pi.InstalledPlugins)
        {
            if(!p.IsLoaded)continue;
            var draw=Read(Read(Local(p),"DalamudInterface")!,"LocalUiBuilder")!;
            var stats=Read(draw,"PluginDrawStatistics")!;
            var m=Methods.GetOrAdd((stats.GetType(),"Reset",0),k=>k.Item1.GetMethod(k.Item2,Flags)??throw new MissingMethodException(k.Item2));
            m.Invoke(stats,null);
        }
    }
    public static void SetEnabled(bool updates,bool value)
    {
        var t=Api(updates?"Game.Framework":"Interface.UiBuilder");
        Property(t,updates?"StatsEnabled":"DoStats").SetValue(null,value);
    }
    public static long VideoBytes()
    {
        // Nullable ValueTuple is boxed as its underlying value when present.
        var svc=Service("Interface.Internal.InterfaceManager");
        var m=Methods.GetOrAdd((svc.GetType(),"GetD3dMemoryInfo",0),k=>k.Item1.GetMethod(k.Item2,Flags)??throw new MissingMethodException(k.Item2));
        return m.Invoke(svc,null) is ValueTuple<long,long> pair?pair.Item1:-1;
    }
    public static bool TextureEnabled()=>(bool)Read(Service("Configuration.Internal.DalamudConfiguration"),"UseTexturePluginTracking")!;
    public static void SetTextureEnabled(bool enabled)
    {
        var cfg=Service("Configuration.Internal.DalamudConfiguration");
        Property(cfg.GetType(),"UseTexturePluginTracking").SetValue(cfg,enabled);
        // Temporary runtime switch. Pulse restores this when monitoring stops.
    }
    public static Dictionary<Guid,long>? Textures()
    {
        if(!TextureEnabled())return null;
        var mgr=Service("Interface.Textures.Internal.TextureManager");
        var output=new Dictionary<Guid,long>();
        var mutex=(System.Threading.Lock)Read(mgr,"BlameTrackerLock")!;
        using(mutex.EnterScope())
        {
            foreach(var tex in (IEnumerable)Read(mgr,"BlameTracker")!)
            {
                try
                {
                    if(tex==null)continue;
                    var owners=Read(tex,"OwnerPlugins")!;
                    Guid[] ids;
                    lock(owners)
                        ids=((IEnumerable)owners).Cast<object>().Select(o=>(Guid)Read(o,"EffectiveWorkingPluginId")!)
                            .Where(x=>x!=Guid.Empty).Distinct().ToArray();
                    if(ids.Length==0)continue;
                    long size=Convert.ToInt64(Read(Read(tex,"RawSpecs")!,"EstimatedBytes"));
                    if(size<=0)continue;
                    foreach(var id in ids)output[id]=output.GetValueOrDefault(id)+size/ids.Length;
                }
                catch { /* An unsupported texture format is omitted. */ }
            }
        }
        return output;
    }
    public static List<Row> Updates()
    {
        var stats = (Dictionary<string,List<double>>)Read(Api("Game.Framework"),"StatsHistory")!;
        return stats.Where(x=>x.Value.Count>0).Select(x=>new Row(x.Key,x.Key,true,x.Value.Average(),x.Value.Max(),Last:x.Value.Last())).ToList();
    }
    public static List<Row> Plugins(IDalamudPluginInterface pi,bool track,out string warning)
    {
        warning="";
        var result=new List<Row>();
        foreach(var p in pi.InstalledPlugins)
        {
            double mean=-1, peak=-1,last=-1; string prefix="";
            bool allowed=false;
            try
            {
                if(track && p.IsLoaded)
                {
                    var ui=Read(Read(Local(p),"DalamudInterface")!,"LocalUiBuilder")!;
                    var stats=Read(ui,"PluginDrawStatistics")!;
                    mean=Milliseconds(Read(stats,"AverageDrawTime"));
                    peak=Milliseconds(Read(stats,"MaxDrawTime"));
                    last=Milliseconds(Read(stats,"LastDrawTime"));
                }
            } catch { warning="Certaines mesures sont indisponibles."; }
            Guid key=default;
            try { key=Key(p); allowed=key!=Guid.Empty && Safe(p);
                if(p.IsLoaded)
                    prefix=(Read(Local(p),"Assembly") as Assembly)?.GetName().Name??p.InternalName;
            }
            catch { warning="Identifiant indisponible pour certains plugins."; }
            result.Add(new(p.Name,p.InternalName,p.IsLoaded,mean,peak,allowed,key,last,Prefix:prefix));
        }
        return result;
    }

    static object[] Copy(object owner,string list)
    {
        using var scope=(IDisposable)Call(owner,"GetSyncScope");
        return ((System.Collections.IEnumerable)Read(owner,list)!).Cast<object>().ToArray();
    }
    static Collection Snapshot(object p)
    {
        var entries=Copy(p,"Plugins").Select(e=>new Entry((Guid)Read(e,"WorkingPluginId")!,
            (string?)Read(e,"InternalName")??"?",(bool)Read(e,"IsEnabled")!)).ToArray();
        return new((Guid)Read(p,"Guid")!, (string)Read(p,"Name")!, (bool)Read(p,"IsDefaultProfile")!,
                   (bool)Read(p,"IsEnabled")!,entries);
    }
    public static Collection[] Collections()=>Copy(Manager(),"Profiles").Select(Snapshot)
        .OrderByDescending(x=>x.Default).ThenBy(x=>x.Name).ToArray();

    public static async Task<Guid> Change(IDalamudPluginInterface pi, Edit edit)
    {
        var mgr=Manager();
        if((bool)Read(mgr,"IsBusy")!) throw new InvalidOperationException("Dalamud est occupé.");
        var objects=Copy(mgr,"Profiles");
        var snapshots=objects.Select(Snapshot).ToArray();
        var name=edit.Name.Trim();
        if(edit.Kind is Op.Create or Op.Rename)
        {
            if(name.Length is 0 or >64 || name.Contains("##") || name.Any(char.IsControl) ||
               snapshots.Any(c=>string.Equals(c.Name,name,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Nom vide, invalide ou déjà utilisé.");
            if(edit.Kind==Op.Create)
            {
                var added=Call(mgr,"AddNewProfile");
                added.GetType().GetProperty("Name",Flags)!.SetValue(added,name);
                return (Guid)Read(added,"Guid")!;
            }
        }
        var previous=edit.Before!;
        int index=Enumerable.Range(0,objects.Length).Single(i=>snapshots[i].Id==previous.Id);
        var p=objects[index];
        var current=snapshots[index];
        if(current.Name!=previous.Name || current.Default!=previous.Default || current.On!=previous.On ||
           !current.Entries.SequenceEqual(previous.Entries))
            throw new InvalidOperationException("Collection modifiée dans Dalamud. Vérifie la liste puis réessaie.");
        if(current.Default && edit.Kind!=Op.Toggle)
            throw new InvalidOperationException("Profil par défaut protégé.");
        if(edit.Kind==Op.Rename)
            p.GetType().GetProperty("Name",Flags)!.SetValue(p,name);
        else if(edit.Kind==Op.Switch)
        {
            if(current.Entries.Any(e=>e.Name=="PulseXIV"))
                throw new InvalidOperationException("Gère la collection contenant Pulse XIV dans /xlplugins.");
            await ((Task)Call(p,"SetStateAsync",!current.On,true)).ConfigureAwait(false);
        }
        else
        {
            var key=edit.Key;
            var plugin=pi.InstalledPlugins.Single(x=>x.InternalName==edit.Name && Key(x)==key);
            if(!Safe(plugin)||key==Guid.Empty)throw new InvalidOperationException("Plugin protégé.");
            var entry=current.Find(key);
            Task task=edit.Kind switch
            {
                Op.Add when entry==null => (Task)Call(p,"AddOrUpdateAsync",key,plugin.InternalName,true,true),
                Op.Remove when entry!=null => (Task)Call(p,"RemoveAsync",key,true,true),
                Op.Toggle when entry!=null => (Task)Call(p,"AddOrUpdateAsync",key,plugin.InternalName,!entry.On,true),
                _=>throw new InvalidOperationException("Opération incompatible avec cette collection.")
            };
            await task.ConfigureAwait(false);
        }
        return current.Id;
    }
}
internal record Entry(Guid Key,string Name,bool On);
internal record Collection(Guid Id,string Name,bool Default,bool On,Entry[] Entries)
{
    public string Label=>Default?"Par défaut":Name;
    public Entry? Find(Guid key)=>key==Guid.Empty?null:Entries.FirstOrDefault(e=>e.Key==key);
}
internal enum Op { Create,Rename,Switch,Add,Remove,Toggle }
internal record Edit(Op Kind,Collection? Before,string Name="",Guid Key=default);
