using System.Reflection;
using Dalamud.Plugin;

namespace PulseXIV;

internal record Row(string Name, string Id, bool Active, double Mean, double Peak, bool Allowed=false, Guid Key=default);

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
            Guid key=default;
            try { key=Key(p); allowed=key!=Guid.Empty && Safe(p); }
            catch { warning="Identifiant indisponible pour certains plugins."; }
            result.Add(new(p.Name,p.InternalName,p.IsLoaded,mean,peak,allowed,key));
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
