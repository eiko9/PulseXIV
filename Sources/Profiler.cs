using System.Diagnostics;
using System.Text.Json;
using Dalamud.Plugin;

namespace PulseXIV;

internal sealed record ProfileRow(string Name,long Samples,long AllocationBytes,long AllocationTicks,long TypeBytes,long TypeTicks);
internal sealed record ProfileResult(int Seconds,long TotalSamples,long TotalAllocationBytes,long TotalAllocationTicks,ProfileRow[] Rows);
internal sealed class Profiler : IDisposable
{
    readonly IDalamudPluginInterface pi;
    CancellationTokenSource? cancel;
    Task<ProfileResult>? task;
    public ProfileResult? Result{get;private set;}
    public string Status{get;private set;}="";
    public bool Active=>task!=null;
    public Profiler(IDalamudPluginInterface pi)=>this.pi=pi;
    public void Start(List<Row> rows)
    {
        if(Active)return;
        // Ambiguous modules are deliberately excluded instead of duplicating samples.
        var map=rows.Where(r=>r.Active&&!string.IsNullOrEmpty(r.Prefix))
            .GroupBy(r=>r.Prefix,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1)
            .ToDictionary(g=>g.Key,g=>g.Single().Name,StringComparer.OrdinalIgnoreCase);
        var helper=Path.Combine(pi.AssemblyLocation.DirectoryName??"","diagnostics","PulseDiagnostics.dll");
        if(!File.Exists(helper)){Status="Module de diagnostic absent. Réinstalle l’archive complète 0.3.0.";return;}
        cancel=new CancellationTokenSource();
        var token=cancel.Token;
        Result=null;Status="Profilage .NET 30 secondes. Une légère surcharge est possible, puis traitement hors jeu.";
        task=Task.Run(()=>Run(helper,map,token),token);
    }
    public void Poll()
    {
        if(task is not {IsCompleted:true})return;
        if(task.IsCompletedSuccessfully)
        {
            Result=task.Result;
            Status=Result.TotalSamples==0&&Result.TotalAllocationTicks==0
                ?"Capture terminée sans échantillons exploitables."
                :"Capture terminée. Estimations par piles .NET ; allocations échantillonnées.";
        }
        else Status=task.IsCanceled?"Diagnostic annulé.":"Profilage indisponible : "+task.Exception!.GetBaseException().Message;
        task=null;cancel?.Dispose();cancel=null;
    }
    public void Cancel()=>cancel?.Cancel();
    static async Task<ProfileResult> Run(string helper,Dictionary<string,string> map,CancellationToken cancel)
    {
        var temp=Path.Combine(Path.GetTempPath(),"PulseXIV-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string mapping=Path.Combine(temp,"plugins.json");
            await File.WriteAllTextAsync(mapping,JsonSerializer.Serialize(map),cancel);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(110));
            var token=timeout.Token;
            var dotnetPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet","dotnet.exe");
            var si=new ProcessStartInfo(File.Exists(dotnetPath)?dotnetPath:"dotnet.exe")
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=temp};
            foreach(var arg in new[]{helper,Environment.ProcessId.ToString(),"30",mapping,temp})si.ArgumentList.Add(arg);
            using var p=Process.Start(si)??throw new InvalidOperationException("Impossible de démarrer dotnet.");
            try
            {
                var stdout=p.StandardOutput.ReadToEndAsync(token);
                var stderr=p.StandardError.ReadToEndAsync(token);
                await p.WaitForExitAsync(token);
                var output=await stdout;var error=await stderr;
                if(p.ExitCode!=0)throw new InvalidOperationException(error.Trim().Length>1000?error.Trim()[..1000]:error.Trim());
                return JsonSerializer.Deserialize<ProfileResult>(await File.ReadAllTextAsync(Path.Combine(temp,"result.json"),token))??throw new InvalidOperationException("Résultat de profilage vide.");
            }
            catch(OperationCanceledException)
            {
                try{if(!p.HasExited){p.Kill(true);await p.WaitForExitAsync();}}catch{}
                if(cancel.IsCancellationRequested)throw;
                throw new TimeoutException("Le profileur n'a pas terminé dans le délai.");
            }
        }
        finally
        {
            try{Directory.Delete(temp,true);}catch{}
        }
    }
    public void Dispose()
    {
        // Cancellation is observed by the background reader; the child is killed on cancellation.
        Cancel();
        if(task!=null){var c=cancel;_=task.ContinueWith(t=>{_ = t.Exception;c?.Dispose();},TaskScheduler.Default);}
        else cancel?.Dispose();
    }
}
