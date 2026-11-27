using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
class Video 
{
    public double Duration,Fps;
    public int Height,Width,Rotation;
    public long Size;
    public List<int> Audio=new List<int>();
    public List<string> Names=new List<string>();
    public string Raw;
}
class Plan 
{
    public long LimitBytes = 20000000;
    public double Duration;
    public int Height,Video,Audio,Crf,AudioBitrate=96;
    public double Fps;
    public bool Strict;
    public string Filter
    {
        get
        {
            return "scale=-2:"+Height+",setsar=1,fps="+Engine.N(Fps);
        }
    }
}
class CutRange
{
    public double Start,End;
    public double Duration { get { return End-Start; } }
}
class Engine 
{
    public static string Root=AppDomain.CurrentDomain.BaseDirectory,Log=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoCompressor","journal.txt");
    public static string N(double d)
    {
        return d.ToString("0.######",CultureInfo.InvariantCulture);
    }
    public static string Q(string s)
    {
        return "\""+s.Replace("\"","\\\"")+"\"";
    }
    public static async Task<string> Run(string exe,string args,CancellationToken ct,Action<double> progress=null,double duration=1,bool includeError=false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Log));
        using(var p=new Process
        {
            StartInfo=new ProcessStartInfo(Path.Combine(Root,exe),args)
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
            }
        }
        )
        {
            p.Start();
            var err=p.StandardError.ReadToEndAsync();
            var output=new System.Text.StringBuilder();
            using(ct.Register(()=>
            {
                try
                {
                    p.Kill();
                }
                catch
                {
                }
            }
            ))
            {
                string line;
                while((line=await p.StandardOutput.ReadLineAsync())!=null)
                {
                    output.AppendLine(line);
                    double v;
                    if(progress!=null&&line.StartsWith("out_time_us=")&&double.TryParse(line.Substring(12),out v))progress(Math.Min(1,v/1000000/duration));
                }
                await Task.Run(()=>p.WaitForExit());
                string error=await err;
                File.AppendAllText(Log,DateTime.Now+" "+exe+" "+args+"\n"+error+"\n");
                ct.ThrowIfCancellationRequested();
                if(p.ExitCode!=0)throw new Exception("Обработка не завершена. Проверьте файл, доступ и свободное место. Подробности в журнале.");
                return includeError ? error : output.ToString();
            }
        }
    }
    public static async Task<Video> Probe(string path,CancellationToken ct)
    {
        string raw=await Run("ffprobe.exe","-v error -show_format -show_streams -of json "+Q(path),ct);
        dynamic d=new JavaScriptSerializer().DeserializeObject(raw);
        var i=new Video
        {
            Raw=raw,Duration=double.Parse(d["format"]["duration"],CultureInfo.InvariantCulture),Size=new FileInfo(path).Length
        }
        ;
        foreach(Dictionary<string,object> s in d["streams"])
        {
            if((string)s["codec_type"]=="video"&&i.Width==0)
            {
                i.Width=Convert.ToInt32(s["width"]);
                i.Height=Convert.ToInt32(s["height"]);
                if(s.ContainsKey("side_data_list"))
                {
                    foreach(Dictionary<string,object> side in (object[])s["side_data_list"])
                    {
                        if(side.ContainsKey("rotation"))i.Rotation=Convert.ToInt32(side["rotation"]);
                    }
                }
                if(Math.Abs(i.Rotation)%180==90)
                {
                    int oldWidth=i.Width;
                    i.Width=i.Height;
                    i.Height=oldWidth;
                }
                var f=((string)s["avg_frame_rate"]).Split('/');
                i.Fps=double.Parse(f[0],CultureInfo.InvariantCulture)/double.Parse(f[1],CultureInfo.InvariantCulture);
                if(s.ContainsKey("color_transfer")&&new[]
                {
                    "smpte2084","arib-std-b67"
                }
                .Contains((string)s["color_transfer"]))throw new Exception("HDR пока не поддерживается. Преобразуйте видео в SDR.");
                if(s.ContainsKey("sample_aspect_ratio")&&!new[]
                {
                    "1:1","N/A"
                }
                .Contains((string)s["sample_aspect_ratio"]))throw new Exception("Видео с неквадратными пикселями пока не поддерживается.");
            }
            if((string)s["codec_type"]=="audio")
            {
                i.Audio.Add(Convert.ToInt32(s["index"]));
                string n="Дорожка "+i.Audio.Count;
                if(s.ContainsKey("tags"))
                {
                    var t=(Dictionary<string,object>)s["tags"];
                    if(t.ContainsKey("name"))n+=" · "+t["name"];
                }
                i.Names.Add(n);
            }
        }
        if(i.Width<2||i.Height<2||!TimeText.Finite(i.Duration)||i.Duration<=0||!TimeText.Finite(i.Fps)||i.Fps<=0)throw new Exception("Не найдено поддерживаемое видео.");
        return i;
    }
    public static Plan Make(Video i,double start,double end,bool strict,int height,int fps,int crf,int bitrate,long limitBytes=20000000,int audioTracks=-1,int audioBitrate=96)
    {
        if(!TimeText.Finite(start)||!TimeText.Finite(end)||!TimeText.Finite(i.Duration)||!TimeText.Finite(i.Fps)||i.Duration<=0||i.Fps<=0||i.Fps>1000||i.Height<2||i.Width<2||height<0||fps<0||fps>240||crf<0||crf>51||bitrate<0||bitrate>200000||start<0||end>i.Duration+.001||end-start<.1-0.000001)throw new Exception("Проверьте начало и конец отрезка.");
        if(limitBytes<100000 || limitBytes>10000000000L)throw new Exception("Лимит: от 0,1 до 10000 МБ.");
        if(audioTracks < -1 || audioTracks>64)throw new Exception("Поддерживается до 64 звуковых дорожек.");
        if(!new[]{64,96,128,192,256,320}.Contains(audioBitrate))throw new ArgumentException("Выберите битрейт звука от 64 до 320 кбит/с.");
        var p=new Plan
        {
            Duration=end-start,Strict=strict,Audio=(audioTracks>=0?audioTracks:i.Audio.Count>0?1:0)*audioBitrate,AudioBitrate=audioBitrate,Crf=crf,LimitBytes=limitBytes
        }
        ;
        p.Video=strict?(int)Math.Min(200000,limitBytes*.95*8/p.Duration/1000)-p.Audio:bitrate;
        if(strict&&p.Video<80)throw new Exception("Лимит слишком мал для этого отрезка. Увеличьте его или сократите видео.");
        int h=strict?(p.Video<450?360:p.Video<1100?480:p.Video<2400?720:1080):height;
        p.Height=Math.Min(i.Height,h==0?i.Height:h);
        p.Height-=p.Height%2;
        p.Fps=Math.Min(i.Fps,strict?30:fps==0?i.Fps:fps);
        return p;
    }
    public static async Task<double> Peak(string input,Video info,double start,double duration,int audio,int mix,CancellationToken ct,double gain=1,double mixGain=1)
    {
        string map=AudioMap(info,audio,mix,gain,mixGain,true);
        ct.ThrowIfCancellationRequested();if(gain==0&&(mix<0||mixGain==0))return Double.NegativeInfinity;
        string log=await Run("ffmpeg.exe","-hide_banner -ss "+N(start)+" -i "+Q(input)+" -t "+N(duration)+map+" -vn -f null NUL",ct,includeError:true);
        var match=System.Text.RegularExpressions.Regex.Match(log,@"max_volume:\s*(-?inf|[-\d.]+) dB");
        if(!match.Success)throw new Exception("Не удалось измерить уровень звука.");
        return match.Groups[1].Value=="-inf" ? Double.NegativeInfinity : Double.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture);
    }
    public static async Task<CutRange> SnapCut(string input,Video info,double start,double end,CancellationToken ct)
    {
        if(!TimeText.Finite(start)||!TimeText.Finite(end)||start<0||end>info.Duration+.001||end-start<.1-.000001)throw new ArgumentException("Проверьте границы обрезки.");
        string raw=await Run("ffprobe.exe","-v error -select_streams v:0 -skip_frame nokey -show_entries frame=best_effort_timestamp_time -of csv=p=0 "+Q(input),ct);
        var points=new List<double>{0,info.Duration};
        foreach(string line in raw.Split('\n'))
        {
            double t;
            if(Double.TryParse(line.Trim().Split(',')[0],NumberStyles.Float,CultureInfo.InvariantCulture,out t) && t>=0 && t<=info.Duration)points.Add(t);
        }
        points.Sort();
        return new CutRange{Start=points.Last(t=>t<=start+.000001),End=points.First(t=>t>=Math.Min(end,info.Duration)-.000001)};
    }
    public static async Task FastCut(string input,string output,Video info,CutRange range,CancellationToken ct,long limitBytes=0)
    {
        if(File.Exists(output)||Path.GetFullPath(input).Equals(Path.GetFullPath(output),StringComparison.OrdinalIgnoreCase))throw new Exception("Выберите новое имя файла.");
        if(range.Start<0||range.End>info.Duration+.001||range.Duration<.1-.000001)throw new ArgumentException("Проверьте границы обрезки.");
        string temp=Path.Combine(Path.GetDirectoryName(output),".vc-"+Guid.NewGuid()+Path.GetExtension(output));
        try
        {
            if(range.Start==0 && Math.Abs(range.End-info.Duration)<.001)
            {
                using(var src=File.OpenRead(input))using(var dst=new FileStream(temp,FileMode.CreateNew))await src.CopyToAsync(dst,81920,ct);
            }
            else await Run("ffmpeg.exe","-v error -y -ss "+N(range.Start)+" -i "+Q(input)+" -t "+N(range.Duration)+" -map 0:v:0 -map 0:a? -c copy -avoid_negative_ts make_zero "+Q(temp),ct);
            if(limitBytes>0 && new FileInfo(temp).Length>=limitBytes)throw new Exception("Обрезка без сжатия превышает выбранный лимит. Используйте сжатие или сократите отрезок.");
            var check=await Probe(temp,ct);
            if(check.Audio.Count!=info.Audio.Count || Math.Abs(check.Duration-range.Duration)>.5)throw new Exception("Проверка быстрой обрезки не пройдена.");
            await Run("ffmpeg.exe","-v error -xerror -i "+Q(temp)+" -f null NUL",ct);
            ct.ThrowIfCancellationRequested();File.Move(temp,output);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    // One audio selection is shared by original playback, sample and final export.
    // Resampling pads each stream onto the same timeline; normalized mixing avoids clipping.
    public static string AudioMap(Video info,int audio,int mixAudio = -1,double gain=1,double mixGain=1,bool measure=false)
    {
        if(!TimeText.Finite(gain)||!TimeText.Finite(mixGain)||gain<0||gain>2||mixGain<0||mixGain>2)throw new ArgumentException("Громкость: от 0 до 200%.");
        string tail=measure?",volumedetect":",alimiter=limit=0.95:level=0:latency=1";
        if(mixAudio >= 0)
        {
            if(audio == mixAudio || !info.Audio.Contains(audio) || !info.Audio.Contains(mixAudio))
                throw new ArgumentException("Для объединения выберите две разные звуковые дорожки.");
            string filter="[0:"+audio+"]aresample=48000:async=1:first_pts=0,aformat=channel_layouts=stereo,volume="+N(gain)+"[mixFirst];"+
                "[0:"+mixAudio+"]aresample=48000:async=1:first_pts=0,aformat=channel_layouts=stereo,volume="+N(mixGain)+"[mixSecond];"+
                "[mixFirst][mixSecond]amix=inputs=2:duration=longest:dropout_transition=0:normalize=1,apad"+tail+"[mixedAudio]";
            return " -filter_complex "+Q(filter)+" -map \"[mixedAudio]\" ";
        }
        if(audio < 0) return " -an ";
        if(!info.Audio.Contains(audio)) throw new ArgumentException("Звуковая дорожка отсутствует.");
        return " -map 0:"+audio+((gain!=1 || measure)?" -af "+Q("volume="+N(gain)+tail):"")+" ";
    }
    public static async Task Encode(string input,string output,Video info,Plan p,double start,double duration,int audio,CancellationToken ct,Action<string,double> progress,int mixAudio = -1,double gain=1,double mixGain=1,bool allAudio=false)
    {
        if(allAudio && p.Audio!=info.Audio.Count*p.AudioBitrate)throw new ArgumentException("Бюджет размера должен учитывать все звуковые дорожки.");
        string audioMap=allAudio?(info.Audio.Count>0?" -map 0:a ":" -an "):AudioMap(info,audio,mixAudio,gain,mixGain);
        if(File.Exists(output)||Path.GetFullPath(input).Equals(Path.GetFullPath(output),StringComparison.OrdinalIgnoreCase))throw new Exception("Выберите новое имя файла.");
        string dir=Path.GetDirectoryName(output);
        Directory.CreateDirectory(dir);
        if(new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace<50000000)throw new Exception("Недостаточно места.");
        string temp=Path.Combine(dir,".vc-"+Guid.NewGuid()+".mp4"),pass=Path.Combine(Path.GetTempPath(),"vc-"+Guid.NewGuid());
        try
        {
            for(int attempt=0;attempt<3;attempt++)
            {
                int br=(int)(p.Video*Math.Pow(.92,attempt));
                string common="-hide_banner -y -ss "+N(start)+" -i "+Q(input)+" -t "+N(duration)+" -map 0:v:0 -vf "+Q(p.Filter)+" -c:v libx264 -preset slow -pix_fmt yuv420p ";
                string a=audioMap+(info.Audio.Count>0&&(allAudio||audio>=0)?" -c:a aac -b:a "+p.AudioBitrate+"k -ac 2 ":"");
                if(p.Strict)
                {
                    await Run("ffmpeg.exe",common+" -b:v "+br+"k -pass 1 -passlogfile "+Q(pass)+" -an -progress pipe:1 -f null NUL",ct,v=>progress("Проход 1 из 2",v),duration);
                    await Run("ffmpeg.exe",common+" -b:v "+br+"k -pass 2 -passlogfile "+Q(pass)+a+" -movflags +faststart -progress pipe:1 "+Q(temp),ct,v=>progress("Проход 2 из 2",v),duration);
                }
                else await Run("ffmpeg.exe",common+(br>0?" -b:v "+br+"k":" -crf "+p.Crf)+a+" -movflags +faststart -progress pipe:1 "+Q(temp),ct,v=>progress("Сжатие",v),duration);
                if(p.Strict&&new FileInfo(temp).Length>=p.LimitBytes)continue;
                progress("Проверка результата",0);
                var check=await Probe(temp,ct);
                if(allAudio && check.Audio.Count!=info.Audio.Count)throw new Exception("Не удалось сохранить все звуковые дорожки.");
                if(Math.Abs(check.Duration-duration)>.3)throw new Exception("Проверка длительности не пройдена.");
                await Run("ffmpeg.exe","-v error -xerror -i "+Q(temp)+" -f null NUL",ct);
                ct.ThrowIfCancellationRequested();
                File.Move(temp,output);
                return;
            }
            throw new Exception("Не удалось уложиться в лимит после трёх попыток.");
        }
        finally
        {
            if(File.Exists(temp))File.Delete(temp);
            foreach(string f in Directory.GetFiles(Path.GetTempPath(),Path.GetFileName(pass)+"*"))File.Delete(f);
        }
    }
}


