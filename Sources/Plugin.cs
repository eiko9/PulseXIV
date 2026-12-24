using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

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
    bool open, updates, byPeak, paused, tracked, onlyGroup;
    long next;
    string query="", group="", name="", warning="", status="";
    List<Row> rows=new();
    Task? work;
    string[] pending=[];
    bool desired;
    string question="";
    static readonly Vector4 Mint=new(.48f,.83f,.73f,1), Gold=new(.95f,.76f,.47f,1), Rose=new(.95f,.57f,.60f,1);
    Vector4 Accent=>cfg.Violet?new(.78f,.69f,.95f,1):new(.53f,.78f,.94f,1);
    double Budget=>1000d/cfg.Fps;
    static Vector4 Tone(double x)=>x>=.10?Rose:x>=.03?Gold:Mint;
    static string Ms(double n)=>n<0?"—":n.ToString("F3");
    public Plugin(IDalamudPluginInterface pi,ICommandManager commands)
    {
        this.pi=pi; this.commands=commands;
        cfg=pi.GetPluginConfig() as Settings ?? new();
        cfg.Fps=Math.Clamp(cfg.Fps,30,240);
        group=cfg.Groups.Keys.FirstOrDefault()??"";
        commands.AddHandler("/pulsexiv",new CommandInfo((_,_)=>Toggle()){HelpMessage="Ouvrir Pulse XIV"});
        pi.UiBuilder.Draw+=Draw;
        pi.UiBuilder.OpenMainUi+=Toggle;
        pi.UiBuilder.OpenConfigUi+=Toggle;
    }
    void Toggle(){open=!open;next=0;pending=[];}
    public void Dispose()
    {
        commands.RemoveHandler("/pulsexiv");
        pi.UiBuilder.Draw-=Draw;
        pi.UiBuilder.OpenMainUi-=Toggle;
        pi.UiBuilder.OpenConfigUi-=Toggle;
    }
    void Save()=>pi.SavePluginConfig(cfg);
    void Refresh()
    {
        if(work is {IsCompleted:true})
        {
            status=work.IsFaulted?"Échec, vérifie /xlplugins : "+work.Exception!.GetBaseException().Message:"Demande traitée. Vérifie les états dans la liste.";
            work=null;next=0;
        }
        if(Environment.TickCount64<next || (paused && next!=0))return;
        next=Environment.TickCount64+1000;
        warning="";
        try
        {
            tracked=Metrics.Enabled(updates);
            rows=updates ? (tracked?Metrics.Updates():new()) : Metrics.Plugins(pi,tracked,out warning);
            Sort();
        }
        catch(Exception e){rows.Clear();warning="Lecture impossible : "+e.GetBaseException().Message;}
    }
    void Sort()=>rows=rows.OrderByDescending(r=>r.Active).ThenByDescending(r=>byPeak?r.Peak:r.Mean).ThenBy(r=>r.Name).ToList();
    void Draw()
    {
        if(!open)return;
        ImGui.SetNextWindowSize(new Vector2(890,575),ImGuiCond.FirstUseEver);
        ImGui.PushStyleColor(ImGuiCol.WindowBg,cfg.Violet?new Vector4(.115f,.094f,.155f,.98f):new Vector4(.065f,.095f,.14f,.98f));
        ImGui.PushStyleColor(ImGuiCol.Header,new Vector4(Accent.X,Accent.Y,Accent.Z,.24f));
        var visible=ImGui.Begin("Pulse XIV###PulseMain",ref open);
        try {if(visible){Refresh();Panel();}}
        finally {ImGui.End();ImGui.PopStyleColor(2);if(!open)pending=[];}
    }
    void Panel()
    {
        ImGui.TextColored(Accent,updates?"MISES À JOUR  /  méthodes":"AFFICHAGE  /  plugins");
        ImGui.SameLine();
        if(ImGui.Button(updates?"Voir les plugins":"Voir les mises à jour"))
        {updates=!updates;query="";pending=[];next=0;Refresh();}
        ImGui.SameLine();
        if(ImGui.Button(paused?"Reprendre":"Pause")){paused=!paused;next=0;}
        ImGui.SameLine();
        if(ImGui.Button(cfg.Violet?"Thème : Brume":"Thème : Nuit")){cfg.Violet=!cfg.Violet;Save();}
        ImGui.SameLine();ImGui.SetNextItemWidth(105);
        if(ImGui.BeginCombo("##fps",cfg.Fps+" FPS"))
        {
            foreach(var fps in new[]{30,60,75,90,100,120,144,165,180,240})
                if(ImGui.Selectable(fps+" FPS",cfg.Fps==fps)){cfg.Fps=fps;Save();}
            ImGui.EndCombo();
        }
        if(!tracked)
        {
            ImGui.TextColored(Gold,updates?"Active Enable Framework Update Tracking dans /xlstats.":"Active Enable Draw Time Tracking dans /xlstats.");
            ImGui.SameLine();if(ImGui.Button("/xlstats"))commands.ProcessCommand("/xlstats");
        }
        else
        {
            var sum=rows.Where(r=>r.Mean>=0).Sum(r=>r.Mean);
            ImGui.TextUnformatted($"Toutes les moyennes   {sum:F2} ms   /   {Budget:F2} ms par image     ({sum/Budget:P1})");
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram,Accent);
            ImGui.ProgressBar((float)Math.Min(1,sum/Budget),new Vector2(-1,6),"");
            ImGui.PopStyleColor();
        }
        if(warning!="")ImGui.TextWrapped(warning);
        ImGui.Separator();
        if(!updates)Collections();
        ImGui.SetNextItemWidth(200);ImGui.InputTextWithHint("##find","Rechercher",ref query,100);
        ImGui.SameLine();if(ImGui.Button(byPeak?"Tri : pic":"Tri : moyenne")){byPeak=!byPeak;Sort();}
        ImGui.SameLine();ImGui.TextColored(Mint,"< 3 %");ImGui.SameLine();ImGui.TextColored(Gold,"3 à 10 %");ImGui.SameLine();ImGui.TextColored(Rose,">= 10 %");
        ImGui.SameLine();ImGui.TextDisabled("du budget / ligne");
        ImGui.TextDisabled("Jauge pleine à 10 % du budget. Le pic est le maximum enregistré, pas sa fréquence.");
        if(work!=null)ImGui.TextColored(Accent,"Modification en cours...");
        if(status!=""){ImGui.TextWrapped(status);ImGui.SameLine();if(ImGui.SmallButton("OK"))status="";}
        if(pending.Length!=0)
        {
            ImGui.TextWrapped(question);
            if(ImGui.Button("Confirmer")){var ids=pending;var target=desired;pending=[];status="";work=Task.Run(()=>Metrics.Apply(pi,ids,target));}
            ImGui.SameLine();if(ImGui.Button("Annuler"))pending=[];
        }
        Table();
    }
    void Collections()
    {
        ImGui.SetNextItemWidth(170);
        if(ImGui.BeginCombo("##groups",group==""?"Collections":group))
        {
            foreach(var key in cfg.Groups.Keys)
                if(ImGui.Selectable(key,key==group))group=key;
            ImGui.EndCombo();
        }
        ImGui.SameLine();ImGui.SetNextItemWidth(160);ImGui.InputTextWithHint("##name","Nom de collection",ref name,40);
        ImGui.SameLine();if(ImGui.Button("+ Créer"))
        {
            var key=name.Trim();
            if(key.Length==0 || key.Contains("##") || cfg.Groups.Keys.Any(k=>string.Equals(k,key,StringComparison.OrdinalIgnoreCase)))status="Choisis un nom unique, sans ##.";
            else{cfg.Groups.Add(key,new());group=key;name="";onlyGroup=false;Save();}
        }
        ImGui.SameLine();if(ImGui.Button("/xlplugins"))commands.ProcessCommand("/xlplugins");
        if(!cfg.Groups.TryGetValue(group,out var set))return;
        ImGui.Checkbox("Filtrer",ref onlyGroup);ImGui.SameLine();
        ImGui.TextColored(Accent,$"{set.Count} membres");ImGui.SameLine();
        if(ImGui.Button("Activer le groupe"))Request(set,true);
        ImGui.SameLine();if(ImGui.Button("Désactiver le groupe"))Request(set,false);
        ImGui.SameLine();if(ImGui.Button("Supprimer si vide") && set.Count==0)
        {cfg.Groups.Remove(group);group=cfg.Groups.Keys.FirstOrDefault()??"";onlyGroup=false;Save();}
    }
    void Request(IEnumerable<string> ids,bool target)
    {
        if(work!=null || paused){status="Reprends le suivi et attends la fin des opérations.";return;}
        var items=rows.Where(r=>ids.Contains(r.Id) && r.Active!=target).ToArray();
        pending=items.Where(r=>r.Allowed).Select(r=>r.Id).Distinct().ToArray();
        desired=target;
        status=pending.Length==0?"Aucun changement disponible. Les plugins protégés se gèrent dans /xlplugins.":"";
        question=(target?"Activer ":"Désactiver ")+string.Join(", ",items.Where(r=>r.Allowed).Select(r=>r.Name))+" ? Profil par défaut enregistré, profils Dalamud réappliqués.";
        if(items.Any(r=>!r.Allowed))question+=" Les lignes protégées seront ignorées.";
    }
    void Table()
    {
        cfg.Groups.TryGetValue(group,out var set);
        if(!ImGui.BeginTable("##metrics"+updates,updates?4:6,ImGuiTableFlags.RowBg|ImGuiTableFlags.ScrollY|ImGuiTableFlags.Resizable,new Vector2(-1,-1)))return;
        try
        {
            ImGui.TableSetupScrollFreeze(0,1);
            if(!updates)ImGui.TableSetupColumn("Groupe",ImGuiTableColumnFlags.WidthFixed,64);
            ImGui.TableSetupColumn(updates?"Méthode":"Plugin",ImGuiTableColumnFlags.WidthStretch,1.35f);
            ImGui.TableSetupColumn("Moy. ms",ImGuiTableColumnFlags.WidthFixed,84);
            ImGui.TableSetupColumn("Moy. / image",ImGuiTableColumnFlags.WidthStretch,1);
            ImGui.TableSetupColumn("Pic ms",ImGuiTableColumnFlags.WidthFixed,84);
            if(!updates)ImGui.TableSetupColumn("Action",ImGuiTableColumnFlags.WidthFixed,110);
            ImGui.TableHeadersRow();
            foreach(var r in rows)
            {
                if(!r.Name.Contains(query,StringComparison.OrdinalIgnoreCase) || (!updates && onlyGroup && set?.Contains(r.Id)!=true))continue;
                ImGui.TableNextRow();
                ImGui.PushID(r.Id);
                if(!updates)
                {
                    ImGui.TableNextColumn();
                    if(set!=null && r.Id!="PulseXIV")
                    {
                        bool member=set.Contains(r.Id);
                        if(ImGui.Checkbox("##member",ref member)){if(member)set.Add(r.Id);else set.Remove(r.Id);Save();}
                    }
                }
                ImGui.TableNextColumn();ImGui.TextUnformatted(r.Name);
                if(ImGui.IsItemHovered())ImGui.SetTooltip(r.Name);
                ImGui.TableNextColumn();ImGui.TextUnformatted(r.Active?Ms(r.Mean):"Inactif");
                ImGui.TableNextColumn();
                if(r.Mean>=0)
                {
                    double ratio=r.Mean/Budget;
                    ImGui.PushStyleColor(ImGuiCol.PlotHistogram,Tone(ratio));
                    ImGui.ProgressBar((float)Math.Min(1,ratio*10),new Vector2(-1,6),"");
                    ImGui.PopStyleColor();ImGui.TextUnformatted(ratio.ToString("P2"));
                }
                ImGui.TableNextColumn();ImGui.TextColored(Tone(r.Peak/Budget),Ms(r.Peak));
                if(!updates)
                {
                    ImGui.TableNextColumn();
                    if(!r.Allowed)ImGui.TextDisabled("Protégé");
                    else if(ImGui.SmallButton(r.Active?"Désactiver":"Activer"))Request(new[]{r.Id},!r.Active);
                }
                ImGui.PopID();
            }
        }finally{ImGui.EndTable();}
    }
}
