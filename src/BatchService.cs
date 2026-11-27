using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

enum BatchAudio { All, MixFirstTwo, First, None }
class BatchOptions
{
    public long LimitBytes=20000000;
    public string Folder;
    public BatchAudio Audio=BatchAudio.All;
    public int AudioBitrate=96;
    public string Suffix="_сжато";
}
class BatchSelection
{
    public readonly List<string> Files=new List<string>();
    public readonly List<string> Issues=new List<string>();
}
class BatchItem:INotifyPropertyChanged
{
    public string Source {get;private set;}
    public string Name {get{return Path.GetFileName(Source);}}
    string status="В очереди",target="",size="";
    double percent;
    public bool Completed,Failed,Canceled;
    public string Status {get{return status;}set{status=value;Changed("Status");}}
    public string Target {get{return target;}set{target=value;Changed("Target");}}
    public string Size {get{return size;}set{size=value;Changed("Size");}}
    public double Percent {get{return percent;}set{percent=value;Changed("Progress");}}
    public string Progress {get{return percent.ToString("0",CultureInfo.CurrentCulture)+"%";}}
    public BatchItem(string source){Source=Path.GetFullPath(source);}
    public event PropertyChangedEventHandler PropertyChanged;
    void Changed(string name){var handler=PropertyChanged;if(handler!=null)handler(this,new PropertyChangedEventArgs(name));}
}
class BatchReport
{
    public int Success,Errors;
    public bool Canceled;
}
static class BatchService
{
    static readonly HashSet<string> Extensions=new HashSet<string>(new[]{".mp4",".mkv",".mov",".avi",".webm",".m4v",".wmv",".mpg",".mpeg",".mts",".m2ts",".ts",".ogv",".flv",".3gp"},StringComparer.OrdinalIgnoreCase);
    static bool Same(string a,string b){return String.Equals(a.TrimEnd(Path.DirectorySeparatorChar),b.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);}
    public static BatchSelection Collect(IEnumerable<string> paths,bool recursive,CancellationToken ct,string excludedFolder=null)
    {
        var result=new BatchSelection();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string excluded=String.IsNullOrWhiteSpace(excludedFolder)?null:Path.GetFullPath(excludedFolder);
        Action<string> add=path=>{if(Extensions.Contains(Path.GetExtension(path))){if(seen.Add(path))result.Files.Add(path);}else result.Issues.Add(Path.GetFileName(path)+": не видео");};
        foreach(string input in paths)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string full=Path.GetFullPath(input);
                if(File.Exists(full)){add(full);continue;}
                if(!Directory.Exists(full)){result.Issues.Add(full+": путь не найден");continue;}
                bool exclude=excluded!=null&&!Same(full,excluded);
                var pending=new Stack<string>();pending.Push(full);var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while(pending.Count>0)
                {
                    ct.ThrowIfCancellationRequested();string folder=pending.Pop();
                    if(!visited.Add(folder)||(exclude&&Same(folder,excluded)))continue;
                    try
                    {
                        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0){result.Issues.Add(folder+": ссылка на папку пропущена");continue;}
                        foreach(string file in Directory.GetFiles(folder).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){ct.ThrowIfCancellationRequested();if(Extensions.Contains(Path.GetExtension(file)))add(file);}
                        if(recursive)foreach(string child in Directory.GetDirectories(folder).OrderByDescending(x=>x,StringComparer.OrdinalIgnoreCase))pending.Push(child);
                    }
                    catch(IOException ex){result.Issues.Add(folder+": "+ex.Message);}
                    catch(UnauthorizedAccessException ex){result.Issues.Add(folder+": "+ex.Message);}
                }
            }
            catch(ArgumentException ex){result.Issues.Add(input+": "+ex.Message);}
            catch(IOException ex){result.Issues.Add(input+": "+ex.Message);}
            catch(UnauthorizedAccessException ex){result.Issues.Add(input+": "+ex.Message);}
        }
        return result;
    }
    public static async Task<BatchReport> Run(IList<BatchItem> items,BatchOptions options,CancellationToken ct,Action<double,string> update)
    {
        if(options.LimitBytes<100000||options.LimitBytes>10000000000L)throw new ArgumentException("Лимит: от 0,1 до 10000 МБ.");
        if(String.IsNullOrWhiteSpace(options.Folder)||!Path.IsPathRooted(options.Folder))throw new ArgumentException("Выберите папку результатов.");
        string folder=Path.GetFullPath(options.Folder);Directory.CreateDirectory(folder);
        var work=items.Where(x=>!x.Completed).ToList();var report=new BatchReport();
        var reserved=new HashSet<string>(items.Select(x=>x.Source),StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<work.Count;i++)
        {
            var item=work[i];
            if(ct.IsCancellationRequested){report.Canceled=true;break;}
            item.Failed=item.Canceled=false;item.Percent=0;item.Size="";item.Target="";item.Status="Анализ видео…";
            try
            {
                var info=await Engine.Probe(item.Source,ct);
                bool all=options.Audio==BatchAudio.All;
                int audio=options.Audio==BatchAudio.None||info.Audio.Count==0?-1:info.Audio[0];
                int mix=options.Audio==BatchAudio.MixFirstTwo&&info.Audio.Count>1?info.Audio[1]:-1;
                var plan=Engine.Make(info,0,info.Duration,true,0,0,24,0,options.LimitBytes,all?info.Audio.Count:audio<0?0:1,options.AudioBitrate);
                string stem=Path.GetFileNameWithoutExtension(item.Source)+options.Suffix,target=Path.Combine(folder,stem+".mp4");int suffix=2;
                while(File.Exists(target)||reserved.Contains(target))target=Path.Combine(folder,stem+"_"+(suffix++)+".mp4");
                reserved.Add(target);item.Target=target;double current=0;int index=i;
                await Engine.Encode(item.Source,target,info,plan,0,info.Duration,audio,ct,(stage,value)=>
                {
                    double fraction=stage.Contains("Проход 1")?value*.45:stage.Contains("Проход 2")?.45+value*.45:.9+value*.09;
                    current=Math.Max(current,fraction);item.Percent=current*100;item.Status=stage;
                    if(update!=null)update((index+current)/work.Count*100,(index+1)+" / "+work.Count+" · "+item.Name+" · "+stage);
                },mix,1,1,all);
                item.Size=(new FileInfo(target).Length/1000000.0).ToString("0.00")+" МБ";item.Percent=100;item.Status="Готово";item.Completed=true;report.Success++;
            }
            catch(OperationCanceledException){item.Canceled=true;item.Status="Отменено";report.Canceled=true;break;}
            catch(Exception ex){item.Failed=true;item.Status="Ошибка: "+ex.Message;report.Errors++;}
            if(update!=null)update((i+1)/(double)work.Count*100,(i+1)+" / "+work.Count+" · "+item.Name+" · "+item.Status);
        }
        if(report.Canceled)foreach(var item in work.Where(x=>!x.Completed&&!x.Failed)){item.Canceled=true;item.Status="Отменено";}
        return report;
    }
}
