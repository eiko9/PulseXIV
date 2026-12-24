using System.Reflection;
using Dalamud.Plugin;

namespace PulseXIV;

internal record Row(string Name, string Id, bool Active, double Mean, double Peak, bool Allowed=false);

internal static class Metrics
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static Type Api(string name) => typeof(IDalamudPluginInterface).Assembly.GetType("Dalamud."+name,true)!;
    static object? Read(object obj, string name)
    {
        var t = obj as Type ?? obj.GetType();
        var p = t.GetProperty(name, Flags) ?? throw new MissingMemberException(t.Name,name);
        return p.GetValue(obj is Type ? null : obj);
    }
    static object Call(object obj, string name, params object[] args)
    {
        var t = obj as Type ?? obj.GetType();
        var m = t.GetMethods(Flags).Single(x=>x.Name==name && x.GetParameters().Length==args.Length);
        return m.Invoke(obj is Type ? null : obj,args) ?? throw new InvalidOperationException(name);
    }
    static object Local(IExposedPlugin p)
    {
        var field = p.GetType().GetFields(Flags).Single(f=>f.FieldType.Name=="LocalPlugin");
        return field.GetValue(p) ?? throw new InvalidOperationException(p.Name);
    }
    static Guid Key(IExposedPlugin p) => (Guid)Read(Local(p),"EffectiveWorkingPluginId")!;
    static object Manager() => Call(Api("Service`1").MakeGenericType(Api("Plugin.Internal.Profiles.ProfileManager")),"Get");
    static bool Safe(IExposedPlugin p) => p.InternalName!="PulseXIV" && !p.IsDev && !p.IsBanned && !p.IsOutdated && !p.IsDecommissioned && !p.IsOrphaned;
    public static bool Enabled(bool updates) => (bool)(updates ? Read(Api("Game.Framework"),"StatsEnabled") : Read(Api("Interface.UiBuilder"),"DoStats"))!;
    public static List<Row> Updates()
    {
        var stats = (Dictionary<string,List<double>>)Read(Api("Game.Framework"),"StatsHistory")!;
        return stats.Where(x=>x.Value.Count>0).Select(x=>new Row(x.Key,x.Key,true,x.Value.Average(),x.Value.Max())).ToList();
    }
    public static List<Row> Plugins(IDalamudPluginInterface pi,bool track,out string warning)
    {
        warning="";
        object? manager=null;
        try { manager=Manager(); } catch { warning="Commandes indisponibles. Utilise /xlplugins."; }
        var result=new List<Row>();
        foreach(var p in pi.InstalledPlugins)
        {
            double mean=-1, peak=-1;
            bool allowed=false;
            try
            {
                if(track && p.IsLoaded)
                {
                    var ui=Read(Read(Local(p),"DalamudInterface")!,"LocalUiBuilder")!;
                    var stats=Read(ui,"PluginDrawStatistics")!;
                    mean=Convert.ToDouble(Read(stats,"AverageDrawTime"))/10000;
                    peak=Convert.ToDouble(Read(stats,"MaxDrawTime"))/10000;
                }
            } catch { warning="Certaines mesures sont indisponibles."; }
            try { allowed=manager!=null && Safe(p) && (bool)Call(manager,"IsInDefaultProfile",Key(p)); }
            catch { warning="Accès aux profils limité. Utilise /xlplugins."; }
            result.Add(new(p.Name,p.InternalName,p.IsLoaded,mean,peak,allowed));
        }
        return result;
    }

    // Only change existing default-profile entries. Never move a plugin between profiles.
    public static async Task Apply(IDalamudPluginInterface pi,string[] ids,bool target)
    {
        var mgr=Manager();
        if((bool)Read(mgr,"IsBusy")!) throw new InvalidOperationException("Dalamud est occupé.");
        var profile=Read(mgr,"DefaultProfile")!;
        var plugins=pi.InstalledPlugins.ToArray();
        var changes=ids.Select(id=>{
            var p=plugins.Single(x=>x.InternalName==id);
            var key=Key(p);
            if(!Safe(p) || key==Guid.Empty || !(bool)Call(mgr,"IsInDefaultProfile",key))
                throw new InvalidOperationException("Gère "+p.Name+" via /xlplugins.");
            return (key,id);
        }).ToArray();
        foreach(var item in changes)
            await ((Task)Call(profile,"AddOrUpdateAsync",item.key,item.id,target,false)).ConfigureAwait(false);
        await ((Task)Call(mgr,"ApplyAllWantStatesAsync","Pulse XIV")).ConfigureAwait(false);
    }
}
