using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

class BatchTests
{
    static int count;
    static void Assert(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);count++;}
    static string Hash(string path){using(var file=File.OpenRead(path))using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(file));}
    [STAThread]static void Main(string[] args){try{Run(args).GetAwaiter().GetResult();}catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}}
    static async Task Run(string[] args)
    {
        Engine.Root=Path.GetFullPath(args[0]);string root=Path.GetFullPath(args[1]);Directory.CreateDirectory(root);
        string inputs=Path.Combine(root,"исходники"),aFolder=Path.Combine(inputs,"A"),bFolder=Path.Combine(inputs,"B");Directory.CreateDirectory(aFolder);Directory.CreateDirectory(bFolder);
        string a=Path.Combine(aFolder,"одинаковое имя.mp4"),b=Path.Combine(bFolder,"одинаковое имя.mp4");
        await Engine.Run("ffmpeg.exe","-v error -y -f lavfi -i testsrc2=size=160x90:rate=30:duration=3 -f lavfi -i sine=frequency=440:duration=3 -f lavfi -i sine=frequency=880:duration=3 -map 0:v -map 1:a -map 2:a -c:v libx264 -preset ultrafast -c:a aac "+Engine.Q(a),CancellationToken.None);File.Copy(a,b);
        string text=Path.Combine(root,"текст.txt");File.WriteAllText(text,"not a video");
        Assert(BatchService.Collect(new[]{a,a.ToUpperInvariant(),text},true,CancellationToken.None).Files.Count==1,"multiple input paths deduplicate case-insensitively");
        Assert(BatchService.Collect(new[]{text},false,CancellationToken.None).Issues.Count==1,"unsupported explicit file is reported");
        Assert(BatchService.Collect(new[]{inputs},false,CancellationToken.None).Files.Count==0,"nonrecursive folder respects checkbox");
        Assert(BatchService.Collect(new[]{inputs},true,CancellationToken.None).Files.Count==2,"recursive folder includes nested videos");
        string excluded=Path.Combine(inputs,"Сжатые видео");Directory.CreateDirectory(excluded);File.Copy(a,Path.Combine(excluded,"old.mp4"));
        Assert(BatchService.Collect(new[]{inputs},true,CancellationToken.None,excluded).Files.Count==2,"destination subfolder is excluded from scan");
        Assert(BatchService.Collect(new[]{excluded},true,CancellationToken.None,excluded).Files.Count==1,"explicit destination input remains selectable");
        Assert(BatchService.Collect(new[]{Path.Combine(root,"нет")},false,CancellationToken.None).Issues.Count==1,"missing source path is reported");
        string folder=Path.Combine(root,"результаты");Directory.CreateDirectory(folder);string sentinel=Path.Combine(folder,"одинаковое имя_сжато.mp4");File.WriteAllText(sentinel,"existing file protected");string sentinelHash=Hash(sentinel),sourceHash=Hash(a);
        string corrupt=Path.Combine(root,"broken.mp4");File.WriteAllText(corrupt,"broken");
        var rows=new[]{new BatchItem(a),new BatchItem(corrupt),new BatchItem(b)};double last=0;
        var report=await BatchService.Run(rows,new BatchOptions{Folder=folder,LimitBytes=200000},CancellationToken.None,(value,message)=>{AssertProgress(value,last);last=value;});
        Assert(report.Success==2&&report.Errors==1&&!report.Canceled,"bad video does not stop remaining queue");
        Assert(rows[0].Completed&&rows[1].Failed&&rows[2].Completed,"per-file terminal states are accurate");
        Assert(rows[0].Target!=rows[2].Target&&rows.All(x=>x.Target!=sentinel),"same basenames get unique result paths");
        Assert(Hash(sentinel)==sentinelHash&&Hash(a)==sourceHash&&Hash(b)==sourceHash,"existing output and both originals are unchanged");
        foreach(var row in rows.Where(x=>x.Completed))
        {
            var info=await Engine.Probe(row.Target,CancellationToken.None);
            Assert(new FileInfo(row.Target).Length<200000&&Math.Abs(info.Duration-3)<.1,"every full video independently meets requested size");
            Assert(info.Audio.Count==2,"default batch export preserves all audio tracks");
        }
        Assert(last==100,"overall progress reaches 100 after processed queue including reported error");
        Assert(!Directory.GetFiles(folder,".vc-*").Any(),"batch leaves no partial output files");
        foreach(BatchAudio audio in new[]{BatchAudio.MixFirstTwo,BatchAudio.First,BatchAudio.None})
        {
            var row=new BatchItem(a);await BatchService.Run(new[]{row},new BatchOptions{Folder=folder,LimitBytes=200000,Audio=audio},CancellationToken.None,null);
            var info=await Engine.Probe(row.Target,CancellationToken.None);
            Assert(row.Completed&&info.Audio.Count==(audio==BatchAudio.None?0:1),"batch audio mode "+audio);
        }
        var customAudio=new BatchItem(a);
        await BatchService.Run(new[]{customAudio},new BatchOptions{Folder=folder,LimitBytes=200000,AudioBitrate=64},CancellationToken.None,null);
        string rates=await Engine.Run("ffprobe.exe","-v error -select_streams a -show_entries stream=bit_rate -of csv=p=0 "+Engine.Q(customAudio.Target),CancellationToken.None);
        Assert(customAudio.Completed&&rates.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).All(x=>Int32.Parse(x)<100000),"batch applies selected bitrate independently to every audio track");
        Assert((await Engine.Probe(customAudio.Target,CancellationToken.None)).Audio.Count==2&&new FileInfo(customAudio.Target).Length<200000,"custom batch audio preserves tracks and size budget");
        var cancelRows=new[]{new BatchItem(a),new BatchItem(b)};
        using(var cancel=new CancellationTokenSource())
        {
            var canceled=await BatchService.Run(cancelRows,new BatchOptions{Folder=folder,LimitBytes=200000},cancel.Token,(value,message)=>{if(cancelRows[0].Completed)cancel.Cancel();});
            Assert(canceled.Canceled&&cancelRows[0].Completed&&cancelRows[1].Canceled,"cancel keeps finished file and marks unprocessed file");
            Assert(File.Exists(cancelRows[0].Target)&&!cancelRows[1].Completed,"cancel preserves completed result on disk");
        }
        var current=new[]{new BatchItem(a)};
        using(var cancel=new CancellationTokenSource())
        {
            var canceled=await BatchService.Run(current,new BatchOptions{Folder=folder,LimitBytes=200000},cancel.Token,(value,message)=>cancel.Cancel());
            Assert(canceled.Canceled&&!current[0].Completed&&!File.Exists(current[0].Target),"cancel current encoding publishes no result");
        }
        var retry=await BatchService.Run(cancelRows,new BatchOptions{Folder=folder,LimitBytes=200000},CancellationToken.None,null);
        Assert(retry.Success==1&&cancelRows.All(x=>x.Completed),"restart resumes unfinished rows without recompressing completed rows");
        bool bad=false;try{await BatchService.Run(new[]{new BatchItem(a)},new BatchOptions{Folder=folder,LimitBytes=0},CancellationToken.None,null);}catch(ArgumentException){bad=true;}
        Assert(bad,"invalid batch limit is rejected before encoding");
        Console.WriteLine("Batch checks passed: "+count);
    }
    static void AssertProgress(double value,double previous){if(value<previous-.00001||value<0||value>100)throw new Exception("Non-monotonic queue progress");}
}
