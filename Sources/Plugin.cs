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
    string query="", name="", warning="", status="";
    List<Row> rows=new();
    Task<Guid>? work;
    Edit? pending;
    Collection[] profiles=[];
    Guid? selected;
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

        commands.AddHandler("/pulsexiv",new CommandInfo((_,_)=>Toggle()){HelpMessage="Ouvrir Pulse XIV"});
        pi.UiBuilder.Draw+=Draw;
        pi.UiBuilder.OpenMainUi+=Toggle;
        pi.UiBuilder.OpenConfigUi+=Toggle;
    }
    void Toggle(){open=!open;next=0;pending=null;}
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
            if(work.IsCompletedSuccessfully){selected=work.Result;name="";status="Collection enregistrée dans Dalamud.";}
            work=null;next=0;
        }
        if(work!=null)return;
        if(Environment.TickCount64<next || (paused && next!=0))return;
        next=Environment.TickCount64+1000;
        warning="";
        try
        {
            tracked=Metrics.Enabled(updates);
            rows=updates ? (tracked?Metrics.Updates():new()) : Metrics.Plugins(pi,tracked,out warning);
            Sort();
            if(!updates)
            {
                try
                {
                    profiles=Metrics.Collections();
                    if(Current==null){selected=profiles.FirstOrDefault()?.Id;pending=null;}
                }
                catch(Exception e){profiles=[];pending=null;warning="Collections inaccessibles : "+e.GetBaseException().Message;}
            }
        }
        catch(Exception e){rows.Clear();profiles=[];pending=null;warning="Lecture impossible : "+e.GetBaseException().Message;}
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
        finally {ImGui.End();ImGui.PopStyleColor(2);if(!open)pending=null;}
    }
    void Panel()
    {
        ImGui.TextColored(Accent,updates?"MISES À JOUR  /  méthodes":"AFFICHAGE  /  plugins");
        ImGui.SameLine();
        if(ImGui.Button(updates?"Voir les plugins":"Voir les mises à jour"))
        {updates=!updates;query="";pending=null;next=0;Refresh();}
        ImGui.SameLine();
        if(ImGui.Button(paused?"Reprendre":"Pause")){paused=!paused;pending=null;next=0;}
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
        if(pending!=null)
        {
            ImGui.TextWrapped(question);
            if(ImGui.Button("Confirmer")){var edit=pending;pending=null;status="";work=Metrics.Change(pi,edit);}
            ImGui.SameLine();if(ImGui.Button("Annuler"))pending=null;
        }
        Table();
    }
    Collection? Current=>profiles.FirstOrDefault(c=>c.Id==selected);
    void Collections()
    {
        ImGui.TextColored(Accent,"Collections Dalamud");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(250);
        if(ImGui.BeginCombo("##profiles",Current?.Label??"Choisir une collection"))
        {
            foreach(var c in profiles)
            {
                ImGui.PushID(c.Id.ToString());
                if(ImGui.Selectable($"{c.Label}  ({c.Entries.Length})  {(c.On?"active":"inactive")}",selected==c.Id))
                { selected=c.Id;pending=null;name=""; }
                ImGui.PopID();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();ImGui.Checkbox("Membres seuls",ref onlyGroup);
        ImGui.SameLine();if(ImGui.Button("/xlplugins"))commands.ProcessCommand("/xlplugins");
        var c0=Current;
        if(c0==null)return;
        ImGui.SetNextItemWidth(180);ImGui.InputTextWithHint("##name","Nom de collection",ref name,64);
        ImGui.SameLine();
        if(ImGui.Button("+ Créer"))Ask(new(Op.Create,null,name),$"Créer « {name} » dans Dalamud ?");
        if(!c0.Default)
        {
            ImGui.SameLine();
            if(ImGui.Button("Renommer"))Ask(new(Op.Rename,c0,name),$"Renommer « {c0.Name} » en « {name} » ?");
            ImGui.SameLine();
            if(ImGui.Button(c0.On?"Désactiver la collection":"Activer la collection"))
                Ask(new(Op.Switch,c0),$"{(c0.On?"Désactiver":"Activer")} « {c0.Name} » ? Les plugins partagés peuvent rester chargés.");
        }
        ImGui.SameLine();
        ImGui.TextColored(c0.On?Mint:Gold,$"{(c0.On?"Active":"Inactive")}  ·  {c0.Entries.Length} membres");
        if(c0.Default)ImGui.TextDisabled("Choisis une collection personnalisée pour ajouter ou retirer des membres.");
        else ImGui.TextDisabled("Membre = appartient à la liste. La dernière colonne règle ce plugin dans cette collection.");
        var missing=c0.Entries.Where(e=>e.Key==Guid.Empty||!rows.Any(r=>r.Key==e.Key)).Select(e=>e.Name).ToArray();
        if(missing.Length!=0)ImGui.TextWrapped("Indisponibles (conservés) : "+string.Join(", ",missing));
    }
    void Ask(Edit action,string prompt)
    {
        if(work!=null||paused){status="Reprends le suivi et attends la fin des opérations.";return;}
        pending=action;question=prompt;status="";
    }
    void Table()
    {
        var profile=Current;
        if(!ImGui.BeginTable("##metrics"+updates,updates?4:6,ImGuiTableFlags.RowBg|ImGuiTableFlags.ScrollY|ImGuiTableFlags.Resizable,new Vector2(-1,-1)))return;
        try
        {
            ImGui.TableSetupScrollFreeze(0,1);
            if(!updates)ImGui.TableSetupColumn("Membre",ImGuiTableColumnFlags.WidthFixed,64);
            ImGui.TableSetupColumn(updates?"Méthode":"Plugin",ImGuiTableColumnFlags.WidthStretch,1.35f);
            ImGui.TableSetupColumn("Moy. ms",ImGuiTableColumnFlags.WidthFixed,84);
            ImGui.TableSetupColumn("Moy. / image",ImGuiTableColumnFlags.WidthStretch,1);
            ImGui.TableSetupColumn("Pic ms",ImGuiTableColumnFlags.WidthFixed,84);
            if(!updates)ImGui.TableSetupColumn("Dans la liste",ImGuiTableColumnFlags.WidthFixed,124);
            ImGui.TableHeadersRow();
            foreach(var r in rows)
            {
                if(!r.Name.Contains(query,StringComparison.OrdinalIgnoreCase) || (!updates && onlyGroup && profile?.Find(r.Key)==null))continue;
                ImGui.TableNextRow();
                ImGui.PushID(r.Key==Guid.Empty?r.Id:r.Key.ToString());
                var entry=profile?.Find(r.Key);
                if(!updates)
                {
                    ImGui.TableNextColumn();
                    if(profile!=null && !profile.Default && r.Allowed)
                    {
                        bool member=entry!=null;
                        if(ImGui.Checkbox("##member",ref member))
                        {
                            var prompt=member
                            ? $"Ajouter {r.Name} à « {profile.Label} » avec le réglage actif ? Il quittera le profil par défaut s’il y figure. Une collection inactive peut le décharger."
                            : $"Retirer {r.Name} de « {profile.Label} » ? Si cette liste est la dernière, Dalamud le remettra dans le profil par défaut.";
                            Ask(new(member?Op.Add:Op.Remove,profile,r.Id,r.Key),prompt);
                        }
                    }
                    else ImGui.TextDisabled(entry==null?"—":"Oui");
                }
                ImGui.TableNextColumn();ImGui.TextUnformatted(r.Name);
                if(!updates)ImGui.TextDisabled(r.Active?"Chargé":"Non chargé");
                if(ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(r.Name);
                    if(!updates)
                        foreach(var list in profiles)
                            if(list.Find(r.Key) is Entry setting)
                                ImGui.TextUnformatted($"{list.Label} · {(list.On?"active":"inactive")} · plugin {(setting.On?"activé":"désactivé")}");
                    ImGui.EndTooltip();
                }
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
                    if(profile==null||entry==null)ImGui.TextDisabled("—");
                    else if(!r.Allowed)ImGui.TextDisabled(entry.On?"Actif (protégé)":"Inactif");
                    else
                    {
                        bool on=entry.On;
                        if(ImGui.Checkbox(on?"Actif##state":"Inactif##state",ref on))
                            Ask(new(Op.Toggle,profile,r.Id,r.Key),$"{(entry.On?"Désactiver":"Activer")} {r.Name} dans « {profile.Label} » uniquement ? Les autres collections conservent leurs réglages.");
                    }
                }
                ImGui.PopID();
            }
        }finally{ImGui.EndTable();}
    }
}
