using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Diagnostics;

namespace PulseXIV;

[Serializable]
public class Settings : IPluginConfiguration
{
    public int Version {get;set;}=1;
    public int Fps {get;set;}=60;
    public bool Violet {get;set;}
    public Dictionary<string,HashSet<string>> Groups {get;set;}=new();
}

public sealed class Plugin : IDalamudPlugin
{
    readonly IDalamudPluginInterface pi;
    readonly ICommandManager commands;
    readonly Settings cfg;
    readonly Monitor monitor;
    readonly Profiler profiler;
    bool open, onlyGroup, activeOnly, byPeak;
    int tab, sortMode;
    long next;
    string query="", name="", warning="", status="";
    List<Row> rows=new();
    List<Row> sorted=new();
    List<Row>? lastRows;
    Collection[] profiles=[];
    Guid? selected;
    Task<Guid>? work;
    Edit? pending;
    string question="";
    static readonly Vector4 Mint=new(.48f,.83f,.73f,1), Gold=new(.95f,.76f,.47f,1), Rose=new(.95f,.57f,.60f,1),
        Muted=new(.64f,.69f,.76f,1);
    Vector4 Accent=>cfg.Violet?new(.78f,.69f,.95f,1):new(.53f,.78f,.94f,1);
    double Budget=>1000d/cfg.Fps;
    static Vector4 Tone(double x)=>x>=.10?Rose:x>=.03?Gold:Mint;
    static string Ms(double n)=>n<0?"—":n.ToString("F3");
    static string Bytes(long n)=>n<0?"—":n>=1024*Analysis.MiB?$"{n/(1024d*Analysis.MiB):F2} Go":$"{n/(double)Analysis.MiB:F0} Mo";
    static string Delta(long n)=>n==long.MinValue?"—":$"{n/(double)Analysis.MiB:+0;-0;0} Mo";
    static string Percent(double n)=>n<0?"—":$"{n:F1} %";
    public Plugin(IDalamudPluginInterface pi,ICommandManager commands,IFramework framework)
    {
        this.pi=pi;this.commands=commands;monitor=new(pi,framework);profiler=new(pi);
        cfg=pi.GetPluginConfig() as Settings??new();cfg.Fps=Math.Clamp(cfg.Fps,30,240);
        commands.AddHandler("/pulsexiv",new CommandInfo((_,_)=>Toggle()){HelpMessage="Ouvrir Pulse XIV"});
        pi.UiBuilder.Draw+=Draw;pi.UiBuilder.OpenMainUi+=Toggle;pi.UiBuilder.OpenConfigUi+=Toggle;
    }
    void Toggle(){open=!open;next=0;pending=null;}
    public void Dispose()
    {
        commands.RemoveHandler("/pulsexiv");pi.UiBuilder.Draw-=Draw;
        pi.UiBuilder.OpenMainUi-=Toggle;pi.UiBuilder.OpenConfigUi-=Toggle;monitor.Dispose();profiler.Dispose();
    }
    void Save()=>pi.SavePluginConfig(cfg);
    void Refresh()
    {
        if(work is {IsCompleted:true})
        {
            status=work.IsFaulted?"Échec : "+work.Exception!.GetBaseException().Message:
                work.IsCanceled?"Opération annulée.":"Collection enregistrée dans Dalamud.";
            if(work.IsCompletedSuccessfully){selected=work.Result;name="";}
            work=null;next=0;
        }
        if(work!=null)return;
        if(monitor.Running)
        {
            var current=tab==2?monitor.Methods:monitor.Rows;
            if(!ReferenceEquals(lastRows,current)){lastRows=current;rows=current;Sort();}
        }
        if(Environment.TickCount64<next)return;
        next=Environment.TickCount64+1000;
        try
        {
            if(!monitor.Running)
            {
                rows=tab==2?monitor.Methods:Metrics.Plugins(pi,false,out warning);lastRows=null;Sort();
            }
            if(tab==1)
            {
                profiles=Metrics.Collections();
                if(Current==null){selected=profiles.FirstOrDefault()?.Id;pending=null;}
            }
        }
        catch(Exception e){warning="Lecture impossible : "+e.GetBaseException().Message;pending=null;}
    }
    void Sort()
    {
        sorted=rows.OrderByDescending(r=>r.Active).ThenByDescending(r=>tab==2
                 ? (byPeak?r.Peak:r.Mean):sortMode switch{1=>r.Mean,2=>r.Framework,3=>r.Peak,4=>r.Texture,_=>Analysis.Total(r)})
                 .ThenBy(r=>r.Name).ToList();
    }
    void Draw()
    {
        // Capture runs even when the main window is closed, only on explicit start.
        if(monitor.Running)
            try{monitor.Tick(ImGui.GetIO().DeltaTime,cfg.Fps);}
            catch(Exception e){status="Suivi arrêté : "+e.GetBaseException().Message;monitor.Stop();}
        profiler.Poll();
        if(!open)return;
        ImGui.SetNextWindowSize(new Vector2(1080,690),ImGuiCond.FirstUseEver);
        ImGui.PushStyleColor(ImGuiCol.WindowBg,cfg.Violet?new Vector4(.115f,.094f,.155f,.98f):new Vector4(.065f,.095f,.14f,.98f));
        ImGui.PushStyleColor(ImGuiCol.Header,new Vector4(Accent.X,Accent.Y,Accent.Z,.24f));
        bool visible=ImGui.Begin("Pulse XIV  ·  0.3.0###PulseMain",ref open);
        try{if(visible){Refresh();Panel();}}
        finally{ImGui.End();ImGui.PopStyleColor(2);if(!open)pending=null;}
    }
    void Panel()
    {
        ImGui.TextColored(Accent,"PULSE XIV");
        ImGui.SameLine();
        if(ImGui.Button(monitor.Running?"Arrêter le suivi":"Démarrer le suivi"))
        {if(monitor.Running){monitor.Stop();profiler.Cancel();}else monitor.Start();next=0;lastRows=null;}
        ImGui.SameLine();
        if(ImGui.Button("Reset Pulse")){monitor.Reset();next=0;lastRows=null;}
        ImGui.SameLine();
        ImGui.BeginDisabled(!monitor.Running);
        if(ImGui.Button("Reset natif")){monitor.ResetNative();next=0;lastRows=null;}
        ImGui.EndDisabled();if(ImGui.IsItemHovered())ImGui.SetTooltip("Réinitialise aussi les statistiques de /xlstats.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(108);
        if(ImGui.BeginCombo("##fps",cfg.Fps+" FPS cible"))
        {
            foreach(var fps in new[]{30,60,75,90,100,120,144,165,180,240})
                if(ImGui.Selectable(fps+" FPS",cfg.Fps==fps)){cfg.Fps=fps;Save();}
            ImGui.EndCombo();
        }
        ImGui.SameLine();if(ImGui.Button(cfg.Violet?"Brume":"Nuit")){cfg.Violet=!cfg.Violet;Save();}
        ImGui.SameLine();ImGui.TextColored(monitor.Running?Mint:Muted,monitor.Running?"Suivi actif":"Suivi arrêté");
        ImGui.Separator();
        var tabs=new[]{"Vue globale","Plugins & collections","Méthodes","Incidents","Comparaison","Profilage .NET"};
        for(int i=0;i<tabs.Length;i++)
        {
            if(i>0)ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button,i==tab?new Vector4(Accent.X,Accent.Y,Accent.Z,.28f):new Vector4(.13f,.16f,.21f,1));
            if(ImGui.Button(tabs[i])){tab=i;next=0;lastRows=null;query="";pending=null;Refresh();}
            ImGui.PopStyleColor();
        }
        if(monitor.Notice!="")ImGui.TextWrapped(monitor.Notice);
        if(warning!="")ImGui.TextWrapped(warning);
        if(work!=null)ImGui.TextColored(Accent,"Modification Dans Dalamud...");
        if(status!=""){ImGui.TextWrapped(status);ImGui.SameLine();if(ImGui.SmallButton("OK"))status="";}
        if(pending!=null)
        {
            ImGui.TextWrapped(question);
            ImGui.BeginDisabled(work!=null);
            if(ImGui.Button("Confirmer")){var edit=pending;pending=null;status="";work=Metrics.Change(pi,edit);}
            ImGui.EndDisabled();ImGui.SameLine();if(ImGui.Button("Annuler"))pending=null;
        }
        ImGui.Separator();
        switch(tab){case 0:Dashboard();break;case 1:PluginPage();break;case 2:MethodPage();break;case 3:IncidentPage();break;case 4:ComparePage();break;case 5:ProfilePage();break;}
    }
    void Metric(string title,string value,string sub,Vector4 color)
    {ImGui.TextDisabled(title);ImGui.TextColored(color,value);ImGui.TextDisabled(sub);}
    void Dashboard()
    {
        var r=monitor.Latest;
        if(r==null){ImGui.TextWrapped("Démarre le suivi pour observer les performances. Les collections sont accessibles même si le suivi est arrêté.");}
        else if(ImGui.BeginTable("##overview",4,ImGuiTableFlags.BordersInnerV|ImGuiTableFlags.SizingStretchSame))
        {
            ImGui.TableNextColumn();Metric("FPS",r.Fps.ToString("F0"),$"{r.FrameMs:F1} ms dernière image",r.Fps>=cfg.Fps*.9?Mint:Gold);
            ImGui.TableNextColumn();Metric("W  ·  .NET",Bytes(r.Working),"Mémoire gérée (globale)",Accent);
            ImGui.TableNextColumn();Metric("V  ·  VRAM",Bytes(r.Video),"Mémoire vidéo (globale)",Accent);
            ImGui.TableNextColumn();Metric("CPU FFXIV",Percent(r.Cpu),"Tous les cœurs",Accent);
            ImGui.TableNextColumn();Metric("RAM résidente",Bytes(r.Resident),"Processus FFXIV",Accent);
            ImGui.TableNextColumn();Metric("Alloc. .NET",r.AllocMiBs.ToString("F1")+" Mo/s","Processus géré entier",Accent);
            ImGui.TableNextColumn();Metric("Mémoire privée",Bytes(r.ProcessMemory),"Octets privés engagés",Accent);
            ImGui.TableNextColumn();Metric("Incidents",monitor.Incidents.Count.ToString(),"Journal de la session",Gold);
            ImGui.EndTable();
        }
        ImGui.Spacing();
        ImGui.BeginDisabled(!monitor.Running);
        if(ImGui.Button(monitor.Diagnostic?$"Arrêter mode détaillé ({monitor.DiagnosticRemaining/1000+1}s)":"Mode détaillé 30 s")){if(monitor.Diagnostic)monitor.EndDiagnostic();else monitor.Diagnose();}
        ImGui.SameLine();
        if(ImGui.Button(monitor.OwnTexture?"Arrêter textures Pulse":"Suivre textures des plugins")){if(monitor.OwnTexture)monitor.TextureOff();else monitor.TextureOn();}
        ImGui.EndDisabled();
        ImGui.SameLine();if(ImGui.SmallButton("/xlstats"))commands.ProcessCommand("/xlstats");
        ImGui.TextDisabled(monitor.TextureAvailable?"Textures suivies : taille estimée des ressources connues (partagées réparties).":"Textures indisponibles ou suivi non activé.");
        ImGui.TextDisabled($"Image lente ≥ {monitor.HitchLimit(cfg.Fps):F0} ms (seuil adapté à la cadence récente). Hausse mémoire +64 Mo / 1 ou 30 s.");
        ImGui.TextDisabled($"{monitor.SlowImages} images lentes observées · pic récent de collecte Pulse : {Ms(monitor.OwnMs)} ms");
        if(r!=null)
        {
            ImGui.Spacing();ImGui.TextColored(Accent,"Historique · jusqu’à 300 échantillons");
            Chart("W  ·  mémoire .NET",x=>x.Working<0?double.NaN:x.Working/(1024d*Analysis.MiB),"Go",Mint);
            Chart("V  ·  mémoire vidéo",x=>x.Video<0?double.NaN:x.Video/(1024d*Analysis.MiB),"Go",Accent);
            Chart("FPS à l’échantillon",x=>x.Fps,"FPS",Gold);
            ImGui.Separator();ImGui.TextColored(Accent,"Plugins les plus coûteux (temps mesurés)");
            foreach(var p in monitor.Rows.Where(p=>p.Active&&Analysis.Total(p)>=0&&p.Id!="PulseXIV").OrderByDescending(Analysis.Total).Take(5))
            {
                double total=Analysis.Total(p);ImGui.TextUnformatted($"{p.Name}   {Ms(total)} ms");
                ImGui.PushStyleColor(ImGuiCol.PlotHistogram,Tone(total/Budget));
                ImGui.ProgressBar((float)Math.Clamp(total/Budget*10,0,1),new Vector2(-1,5),"");ImGui.PopStyleColor();
            }
            ImGui.TextDisabled($"{monitor.Unmatched} méthodes non attribuées. Le cumul est une approximation.");
        }
    }
    void Chart(string label,Func<Resources,double> val,string units,Vector4 color)
    {
        var data=monitor.History;
        double min=double.PositiveInfinity,max=double.NegativeInfinity;
        foreach(var sample in data){double v=val(sample);if(double.IsFinite(v)){min=Math.Min(min,v);max=Math.Max(max,v);}}
        if(!double.IsFinite(min)){ImGui.TextDisabled(label+"  —");return;}
        double top=max==min?min+1:max, span=Math.Max(.00001,top-min);
        ImGui.TextDisabled($"{label}   {min:F2}–{max:F2} {units}");
        var pos=ImGui.GetCursorScreenPos();float w=Math.Max(30,ImGui.GetContentRegionAvail().X),h=47;
        var dl=ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos,pos+new Vector2(w,h),ImGui.GetColorU32(new Vector4(.08f,.12f,.18f,1)),4);
        int i=0;Vector2? prev=null;
        foreach(var sample in data)
        {
            double v=val(sample);
            if(!double.IsFinite(v)){prev=null;i++;continue;}
            var pt=pos+new Vector2(w*i/Math.Max(1,data.Count-1),h-3-(float)((v-min)/span)*(h-6));
            if(prev.HasValue)dl.AddLine(prev.Value,pt,ImGui.GetColorU32(color),1.6f);
            prev=pt;i++;
        }
        ImGui.Dummy(new Vector2(w,h));
    }
    Collection? Current=>profiles.FirstOrDefault(c=>c.Id==selected);
    void PluginPage()
    {
        if(ImGui.BeginChild("##sidebar",new Vector2(205,0),true))
        {
            ImGui.TextColored(Accent,"COLLECTIONS");ImGui.TextDisabled("Listes de Dalamud");
            foreach(var c in profiles)
            {
                ImGui.PushID(c.Id.ToString());
                ImGui.PushStyleColor(ImGuiCol.Text,c.On?Mint:Muted);
                if(ImGui.Selectable($"{c.Label} ({c.Entries.Length})",selected==c.Id))
                {selected=c.Id;pending=null;name="";}ImGui.PopStyleColor();
                if(ImGui.IsItemHovered())ImGui.SetTooltip(c.On?"Collection active":"Collection inactive");
                ImGui.PopID();
            }
            ImGui.Separator();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##name","Nom de collection",ref name,64);
            ImGui.BeginDisabled(work!=null);
            if(ImGui.Button("+ Créer",new Vector2(-1,0)))Ask(new(Op.Create,null,name),$"Créer « {name} » dans Dalamud ?");
            if(Current is {Default:false} c0)
            {
                if(ImGui.Button("Renommer",new Vector2(-1,0)))Ask(new(Op.Rename,c0,name),$"Renommer « {c0.Name} » en « {name} » ?");
                if(ImGui.Button(c0.On?"Désactiver":"Activer",new Vector2(-1,0)))Ask(new(Op.Switch,c0),$"{(c0.On?"Désactiver":"Activer")} « {c0.Name} » ? Les plugins partagés peuvent rester chargés.");
            }
            ImGui.EndDisabled();
            if(ImGui.Button("/xlplugins",new Vector2(-1,0)))commands.ProcessCommand("/xlplugins");
        }
        ImGui.EndChild();ImGui.SameLine();
        if(ImGui.BeginChild("##pluginbody",new Vector2(0,0),false))
        {
            if(Current is { } p)
            {
                ImGui.TextColored(Accent,p.Label);ImGui.SameLine();ImGui.TextDisabled(p.On?"Active":"Inactive");
                ImGui.Checkbox("Membres seuls",ref onlyGroup);ImGui.SameLine();ImGui.Checkbox("Chargés seuls",ref activeOnly);
                ImGui.TextDisabled(p.Default?"Profil par défaut · réglages individuels":"Cocher Membre ajoute le plugin à la collection sélectionnée.");
                var missing=p.Entries.Where(e=>e.Key==Guid.Empty||!rows.Any(r=>r.Key==e.Key)).Select(e=>e.Name).ToArray();
                if(missing.Length!=0)ImGui.TextWrapped("Indisponibles (conservés) : "+string.Join(", ",missing));
            }
            ImGui.SetNextItemWidth(180);ImGui.InputTextWithHint("##find","Rechercher",ref query,100);
            ImGui.SameLine();ImGui.SetNextItemWidth(145);
            string[] sorts=["Temps cumulé","Draw","Framework","Pic Draw","Textures"];
            if(ImGui.BeginCombo("##sort",sorts[sortMode]))
            {
                for(int i=0;i<sorts.Length;i++)if(ImGui.Selectable(sorts[i],sortMode==i)){sortMode=i;Sort();}
                ImGui.EndCombo();
            }
            ImGui.TextDisabled("ms · cumul approx. · textures suivies uniquement. Survole le nom pour les détails.");
            PluginTable();
        }
        ImGui.EndChild();
    }
    void Ask(Edit action,string prompt)
    {if(work!=null){status="Attends la fin de l’opération.";return;}pending=action;question=prompt;status="";}
    void PluginTable()
    {
        var profile=Current;
        if(!ImGui.BeginTable("##plugins",8,ImGuiTableFlags.RowBg|ImGuiTableFlags.ScrollY|ImGuiTableFlags.Resizable,new Vector2(-1,-1)))return;
        try
        {
            ImGui.TableSetupScrollFreeze(0,1);
            ImGui.TableSetupColumn("Membre",ImGuiTableColumnFlags.WidthFixed,56);
            ImGui.TableSetupColumn("Plugin",ImGuiTableColumnFlags.WidthStretch,1.35f);
            ImGui.TableSetupColumn("Draw",ImGuiTableColumnFlags.WidthFixed,60);
            ImGui.TableSetupColumn("Framework",ImGuiTableColumnFlags.WidthFixed,78);
            ImGui.TableSetupColumn("Total",ImGuiTableColumnFlags.WidthFixed,64);
            ImGui.TableSetupColumn("Pic Draw",ImGuiTableColumnFlags.WidthFixed,68);
            ImGui.TableSetupColumn("Textures",ImGuiTableColumnFlags.WidthFixed,78);
            ImGui.TableSetupColumn("Dans la liste",ImGuiTableColumnFlags.WidthFixed,94);
            ImGui.TableHeadersRow();
            foreach(var r in sorted)
            {
                if(!r.Name.Contains(query,StringComparison.OrdinalIgnoreCase)||activeOnly&&!r.Active||onlyGroup&&profile?.Find(r.Key)==null)continue;
                ImGui.TableNextRow();ImGui.PushID(r.Key==Guid.Empty?r.Id:r.Key.ToString());
                var entry=profile?.Find(r.Key);
                ImGui.TableNextColumn();
                if(profile!=null&&!profile.Default&&r.Allowed)
                {
                    bool member=entry!=null;ImGui.BeginDisabled(work!=null);
                    if(ImGui.Checkbox("##member",ref member))
                    {
                        var prompt=member?$"Ajouter {r.Name} à « {profile.Label} » ? Il quittera le profil par défaut s’il y figure.":$"Retirer {r.Name} de « {profile.Label} » ? S’il s’agit de sa dernière liste, Dalamud le remettra dans le profil par défaut.";
                        Ask(new(member?Op.Add:Op.Remove,profile,r.Id,r.Key),prompt);
                    }
                    ImGui.EndDisabled();
                }else ImGui.TextDisabled(entry==null?"—":"Oui");
                ImGui.TableNextColumn();ImGui.TextUnformatted(r.Name);
                if(ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();ImGui.TextUnformatted(r.Name);
                    foreach(var list in profiles)
                        if(list.Find(r.Key) is Entry setting)ImGui.TextUnformatted($"{list.Label} · {(list.On?"active":"inactive")} · plugin {(setting.On?"activé":"désactivé")}");
                    ImGui.TextDisabled($"Draw récent {Ms(r.Last)} ms | Framework récent {Ms(r.FrameworkLast)} ms");
                    ImGui.EndTooltip();
                }
                ImGui.TextColored(r.Active?Mint:Muted,r.Active?"Chargé":"Non chargé");
                ImGui.TableNextColumn();ImGui.TextUnformatted(Ms(r.Mean));
                ImGui.TableNextColumn();ImGui.TextUnformatted(Ms(r.Framework));
                ImGui.TableNextColumn();double total=Analysis.Total(r);
                ImGui.TextColored(total<0?Muted:Tone(total/Budget),Ms(total));
                if(total>=0)
                {ImGui.PushStyleColor(ImGuiCol.PlotHistogram,Tone(total/Budget));ImGui.ProgressBar((float)Math.Clamp(total/Budget*10,0,1),new Vector2(-1,4),"");ImGui.PopStyleColor();}
                ImGui.TableNextColumn();ImGui.TextColored(r.Peak<0?Muted:Tone(r.Peak/Budget),Ms(r.Peak));
                ImGui.TableNextColumn();ImGui.TextUnformatted(Bytes(r.Texture));
                ImGui.TableNextColumn();
                if(profile==null||entry==null)ImGui.TextDisabled("—");
                else if(!r.Allowed)ImGui.TextDisabled(entry.On?"Actif (prot.)":"Inactif");
                else
                {
                    bool on=entry.On;ImGui.BeginDisabled(work!=null);
                    if(ImGui.Checkbox(on?"Actif##state":"Inactif##state",ref on))
                        Ask(new(Op.Toggle,profile,r.Id,r.Key),$"{(entry.On?"Désactiver":"Activer")} {r.Name} dans « {profile.Label} » uniquement ? Les autres collections sont préservées.");
                    ImGui.EndDisabled();
                }
                ImGui.PopID();
            }
        }finally{ImGui.EndTable();}
    }
    void MethodPage()
    {
        ImGui.TextDisabled("Méthodes Framework brutes. Les bibliothèques partagées peuvent rester non attribuées.");
        ImGui.SetNextItemWidth(240);ImGui.InputTextWithHint("##searchmethod","Rechercher une méthode",ref query,100);
        ImGui.SameLine();if(ImGui.Button(byPeak?"Tri : pic":"Tri : moyenne")){byPeak=!byPeak;Sort();}
        if(ImGui.BeginTable("##methods",4,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|ImGuiTableFlags.Resizable,new Vector2(-1,-1)))
        {
            ImGui.TableSetupScrollFreeze(0,1);
            ImGui.TableSetupColumn("Méthode",ImGuiTableColumnFlags.WidthStretch,1);
            ImGui.TableSetupColumn("Moyenne",ImGuiTableColumnFlags.WidthFixed,90);
            ImGui.TableSetupColumn("Dernier",ImGuiTableColumnFlags.WidthFixed,90);
            ImGui.TableSetupColumn("Pic",ImGuiTableColumnFlags.WidthFixed,90);ImGui.TableHeadersRow();
            foreach(var r in sorted)
            {
                if(!r.Name.Contains(query,StringComparison.OrdinalIgnoreCase))continue;
                ImGui.TableNextRow();ImGui.TableNextColumn();ImGui.TextUnformatted(r.Name);if(ImGui.IsItemHovered())ImGui.SetTooltip(r.Name);
                ImGui.TableNextColumn();ImGui.TextUnformatted(Ms(r.Mean));ImGui.TableNextColumn();ImGui.TextUnformatted(Ms(r.Last));ImGui.TableNextColumn();ImGui.TextColored(Tone(r.Peak/Budget),Ms(r.Peak));
            }
            ImGui.EndTable();
        }
    }
    void IncidentPage()
    {
        ImGui.TextColored(Accent,"Journal d'incidents");
        ImGui.TextWrapped("Indices temporels : un candidat est une piste. Les valeurs W/V sont globales. Une image lente n'est pas forcément due à un plugin.");
        ImGui.TextDisabled("Échantillons proches de l’incident, sans garantie du même frame. Les hausses de mémoire sont suivies indépendamment.");
        var counts=monitor.Incidents.SelectMany(e=>e.Suspects).GroupBy(x=>x.Name).OrderByDescending(x=>x.Count()).Take(5);
        foreach(var c in counts)ImGui.TextColored(Gold,$"{c.Key} · {c.Count()} occurrence(s)");
        ImGui.Separator();
        if(ImGui.BeginChild("##incidents",new Vector2(0,0),false))
        {
            int id=0;
            foreach(var e in monitor.Incidents.Reverse())
            {
                ImGui.PushID(id++);
                if(ImGui.CollapsingHeader($"{e.Time:HH:mm:ss} · {e.Kind} · {e.FrameMs:F1} ms"))
                {
                    ImGui.TextUnformatted($"W {Delta(e.WDelta)}   V {Delta(e.VDelta)}");
                    if(e.Suspects.Length==0)ImGui.TextDisabled("Aucun candidat attribuable par les métriques.");
                    foreach(var c in e.Suspects)
                    {ImGui.TextColored(Gold,c.Name);ImGui.SameLine();ImGui.TextUnformatted($"{c.CallbackMs:F2} ms · {c.Evidence}");if(c.TextureChange>0)ImGui.TextDisabled("Textures : +"+Bytes(c.TextureChange));}
                }
                ImGui.PopID();
            }
        }ImGui.EndChild();
    }
    void ComparePage()
    {
        ImGui.TextColored(Accent,"Comparaison avant / après");
        ImGui.TextWrapped("Marque une référence, puis change une collection ou un plugin. Reviens ici après au moins 10 secondes dans les mêmes conditions. Les moyennes portent sur jusqu’à dix échantillons.");
        ImGui.BeginDisabled(!monitor.Running||monitor.Latest==null);
        if(ImGui.Button("Marquer une référence"))monitor.Mark();
        ImGui.EndDisabled();
        ImGui.SameLine();if(ImGui.Button("Effacer référence"))monitor.ClearMark();
        if(monitor.Before is not { } before||monitor.Smoothed() is not { } after)return;
        ImGui.TextDisabled($"Référence {before.Sample.Time:HH:mm:ss} · dernier échantillon {after.Time:HH:mm:ss}");
        if(ImGui.BeginTable("##comparison",4,ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerV))
        {
            foreach(string header in new[]{"Ressource","Avant","Après","Variation"})ImGui.TableSetupColumn(header);
            ImGui.TableHeadersRow();
            void R(string name,string a,string b,string d){ImGui.TableNextRow();ImGui.TableNextColumn();ImGui.TextUnformatted(name);ImGui.TableNextColumn();ImGui.TextUnformatted(a);ImGui.TableNextColumn();ImGui.TextUnformatted(b);ImGui.TableNextColumn();ImGui.TextUnformatted(d);}
            var old=before.Sample;
            R("W · .NET",Bytes(old.Working),Bytes(after.Working),Delta(Analysis.Diff(after.Working,old.Working)));
            R("V · VRAM",Bytes(old.Video),Bytes(after.Video),Delta(Analysis.Diff(after.Video,old.Video)));
            R("RAM résidente",Bytes(old.Resident),Bytes(after.Resident),Delta(Analysis.Diff(after.Resident,old.Resident)));
            R("Mémoire privée",Bytes(old.ProcessMemory),Bytes(after.ProcessMemory),Delta(Analysis.Diff(after.ProcessMemory,old.ProcessMemory)));
            R("CPU FFXIV",Percent(old.Cpu),Percent(after.Cpu),old.Cpu<0||after.Cpu<0?"—":$"{after.Cpu-old.Cpu:+0.0;-0.0;0.0} pts");
            R("FPS",old.Fps.ToString("F1"),after.Fps.ToString("F1"),$"{after.Fps-old.Fps:+0.0;-0.0;0.0}");
            R("Alloc. .NET",$"{old.AllocMiBs:F1} Mo/s",$"{after.AllocMiBs:F1} Mo/s",$"{after.AllocMiBs-old.AllocMiBs:+0.0;-0.0;0.0} Mo/s");
            ImGui.EndTable();
        }
        var active=monitor.Rows.Where(x=>x.Active).Select(x=>x.Name).ToHashSet();
        ImGui.TextWrapped("Déchargés : "+string.Join(", ",before.Active.Where(x=>!active.Contains(x))));
        ImGui.TextWrapped("Chargés : "+string.Join(", ",active.Except(before.Active)));
        ImGui.TextDisabled("La mémoire peut rester en cache après déchargement. Comparaison indicative, aucun test de causalité automatique.");
    }
    void ProfilePage()
    {
        ImGui.TextColored(Accent,"Profilage .NET ponctuel");
        ImGui.TextWrapped("Ce mode lance un processus .NET externe pendant 30 secondes. Il observe les piles gérées et les événements d’allocation. Le jeu peut être moins fluide pendant la capture. Les résultats restent sur ton PC et les traces temporaires sont supprimées après traitement.");
        if(profiler.Active)
        {
            if(ImGui.Button("Annuler la capture"))profiler.Cancel();
        }
        else
        {
            ImGui.BeginDisabled(!monitor.Running||monitor.Rows.Count==0);
            if(ImGui.Button("Lancer une capture 30 s"))profiler.Start(monitor.Rows);
            ImGui.EndDisabled();
        }
        if(profiler.Status!="")ImGui.TextWrapped(profiler.Status);
        ImGui.TextDisabled("Requiert .NET 10 sur Windows et le port de diagnostic du runtime disponible.");
        if(profiler.Result is not { } result)return;
        ImGui.Separator();
        var attributed=result.Rows.Sum(x=>x.Samples);var bytes=result.Rows.Sum(x=>x.AllocationBytes);var typeBytes=result.Rows.Sum(x=>x.TypeBytes);
        ImGui.TextUnformatted($"Échantillons attribués : {attributed:N0} / {result.TotalSamples:N0}");
        ImGui.TextUnformatted($"Allocations attribuées par pile : {Bytes(bytes)} / {Bytes(result.TotalAllocationBytes)}");
        ImGui.TextUnformatted($"Allocations sans pile, rattachées à un type : {Bytes(typeBytes)}");
        ImGui.TextDisabled("Les piles de threads peuvent inclure des attentes. Leur part n’est pas un % CPU réel.");
        ImGui.TextDisabled("Les allocations échantillonnées ne mesurent pas la mémoire encore retenue. Un type n’identifie pas le code appelant.");
        if(ImGui.BeginTable("##profiler",5,ImGuiTableFlags.RowBg|ImGuiTableFlags.Resizable|ImGuiTableFlags.ScrollY,new Vector2(-1,-1)))
        {
            ImGui.TableSetupColumn("Plugin");ImGui.TableSetupColumn("Piles observées");
            ImGui.TableSetupColumn("Part des échantillons");ImGui.TableSetupColumn("Alloc. pile / s");ImGui.TableSetupColumn("Alloc. type / s");ImGui.TableHeadersRow();
            foreach(var row in result.Rows.OrderByDescending(x=>x.Samples).ThenByDescending(x=>x.AllocationBytes+x.TypeBytes))
            {
                ImGui.TableNextRow();ImGui.TableNextColumn();ImGui.TextUnformatted(row.Name);
                ImGui.TableNextColumn();ImGui.TextUnformatted(row.Samples.ToString("N0"));
                ImGui.TableNextColumn();ImGui.TextUnformatted(result.TotalSamples==0?"—":$"{row.Samples/(double)result.TotalSamples:P1}");
                ImGui.TableNextColumn();ImGui.TextUnformatted(row.AllocationTicks==0?"—":$"{row.AllocationBytes/(double)Analysis.MiB/result.Seconds:F2} Mo/s");
                ImGui.TableNextColumn();ImGui.TextUnformatted(row.TypeTicks==0?"—":$"{row.TypeBytes/(double)Analysis.MiB/result.Seconds:F2} Mo/s");
            }
            ImGui.EndTable();
        }
    }

}
