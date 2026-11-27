using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

class Regressions
{
    static int count;
    static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name); count++;
    }
    static void Reject(Action action, string name)
    {
        bool rejected = false;
        try { action(); } catch (Exception) { rejected = true; }
        Assert(rejected, name);
    }
    static double TonePower(byte[] pcm, double frequency)
    {
        double coefficient = 2 * Math.Cos(2 * Math.PI * frequency / 8000), previous = 0, previous2 = 0;
        for (int j = 0; j < Math.Min(8000, pcm.Length / 4); j++)
        {
            double next = BitConverter.ToSingle(pcm, j * 4) + coefficient * previous - previous2;
            previous2 = previous; previous = next;
        }
        return previous * previous + previous2 * previous2 - coefficient * previous * previous2;
    }
    [STAThread]
    static void Main(string[] args) { Run(args).GetAwaiter().GetResult(); }
    static async Task Run(string[] args)
    {
        Engine.Root = Path.GetFullPath(args[0]);
        string folder = Path.GetFullPath(args[1]); Directory.CreateDirectory(folder);
        var i = new Video { Width = 640, Height = 360, Fps = 30, Duration = 10 };
        foreach (double bad in new[] { Double.NaN, Double.PositiveInfinity, Double.NegativeInfinity, -1 })
        {
            Reject(() => Engine.Make(i, bad, 5, false, 0, 0, 24, 0), "invalid start " + bad);
            Reject(() => Engine.Make(i, 0, bad, false, 0, 0, 24, 0), "invalid end " + bad);
        }
        Reject(() => Engine.Make(i, 0, 11, false, 0, 0, 24, 0), "end beyond video");
        Reject(() => Engine.Make(i, 0, 5, false, 0, 0, 24, -1), "negative bitrate");
        Assert(Math.Abs(Engine.Make(i, .2, .3, false, 0, 0, 24, 0).Duration - .1) < .000001, "100ms trim tolerates floating point rounding");
        Reject(() => Engine.Make(i, 0, 5, false, 0, -1, 24, 0), "negative fps");
        var badSize = new Video { Width = 0, Height = 360, Fps = 30, Duration = 10 };
        Reject(() => Engine.Make(badSize, 0, 5, false, 0, 0, 24, 0), "invalid dimensions");
        double time;
        Assert(TimeText.Parse("01:23.450", out time) && Math.Abs(time - 83.45) < .00001, "precise time");
        Assert(TimeText.Parse("83,450", out time) && Math.Abs(time - 83.45) < .00001, "decimal comma");
        foreach (string text in new[] { "", "NaN", "Infinity", "-1", "00:70", "60:60" })
            Assert(!TimeText.Parse(text, out time), "invalid time text " + text);
        Assert(TimeText.Format(164.177146) == "02:44.177", "readable milliseconds");
        var fractional = new VideoState { Info = new Video { Duration = 10.0007 } };
        fractional.SetRange(1, 10.001);
        Assert(fractional.End == 10.0007, "rounded millisecond end normalizes to exact media end");
        Reject(() => fractional.SetRange(1, 10.01), "out-of-range end remains rejected");
        var state = new VideoState { Info = i, Start = 0, End = 10 };
        state.SetBoundary(true, 20); Assert(state.Start == 9.9, "start cannot cross end");
        state.SetBoundary(false, -2); Assert(state.End >= state.Start + .0999, "end cannot cross start");
        state.SetPosition(3); Assert(state.Start == 9.9, "seek does not change trim");
        string settings = Path.Combine(folder, "broken-settings.txt");
        File.WriteAllLines(settings, new[] { "?:invalid", "999", "-1", "NaN", "5000", "-123" });
        var prefs = Preferences.Read(settings);
        Assert(prefs.Mode == 1 && prefs.Quality == 1 && prefs.Resolution == 0 && prefs.Fps == 0 && prefs.Bitrate == 0, "corrupt preferences bounded");
        Assert(prefs.Language=="ru","legacy settings default to Russian");
        Assert(prefs.AudioBitrate==96,"legacy settings retain 96 kbps audio");
        string oldSettingsPath=Preferences.PathName;Preferences.PathName=Path.Combine(folder,"language-settings.txt");
        try{prefs.Language="en";prefs.AudioBitrate=192;prefs.Save();Assert(Preferences.Read(Preferences.PathName).Language=="en","English language preference persists");
            Assert(Preferences.Read(Preferences.PathName).AudioBitrate==192,"audio compression preference persists");
            prefs.Language="invalid";prefs.Save();Assert(Preferences.Read(Preferences.PathName).Language=="ru","unsupported language falls back to Russian");}
        finally{Preferences.PathName=oldSettingsPath;}

        string source = Path.Combine(folder, "две дорожки.mp4");
        await Engine.Run("ffmpeg.exe", "-v error -y -f lavfi -i testsrc2=size=640x360:rate=30:duration=3 -f lavfi -i sine=frequency=440:duration=3 -f lavfi -i sine=frequency=880:duration=3 -map 0:v -map 1:a -map 2:a -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac " + Engine.Q(source), CancellationToken.None);
        var dual = await Engine.Probe(source, CancellationToken.None);
        Assert(dual.Audio.Count == 2, "distinct audio fixture");
        var lowAudio=Engine.Make(dual,0,dual.Duration,true,0,0,24,0,200000,1,64);
        var highAudio=Engine.Make(dual,0,dual.Duration,true,0,0,24,0,200000,1,256);
        Assert(lowAudio.Audio==64&&highAudio.Audio==256&&lowAudio.Video-highAudio.Video==192,"audio bitrate is deducted from strict video budget");
        Reject(()=>Engine.Make(dual,0,dual.Duration,true,0,0,24,0,200000,1,0),"invalid audio bitrate rejected");
        string lowOutput=Path.Combine(folder,"audio-64.mp4"),highOutput=Path.Combine(folder,"audio-256.mp4");
        await Engine.Encode(source,lowOutput,dual,lowAudio,0,dual.Duration,dual.Audio[0],CancellationToken.None,(s,v)=>{});
        await Engine.Encode(source,highOutput,dual,highAudio,0,dual.Duration,dual.Audio[0],CancellationToken.None,(s,v)=>{});
        double lowRate=Double.Parse((await Engine.Run("ffprobe.exe","-v error -select_streams a:0 -show_entries stream=bit_rate -of csv=p=0 "+Engine.Q(lowOutput),CancellationToken.None)).Trim(),System.Globalization.CultureInfo.InvariantCulture);
        double highRate=Double.Parse((await Engine.Run("ffprobe.exe","-v error -select_streams a:0 -show_entries stream=bit_rate -of csv=p=0 "+Engine.Q(highOutput),CancellationToken.None)).Trim(),System.Globalization.CultureInfo.InvariantCulture);
        Assert(lowRate<100000&&highRate>lowRate*1.3,"real AAC export applies selected audio bitrate");
        Assert(new FileInfo(lowOutput).Length<200000&&new FileInfo(highOutput).Length<200000,"custom audio bitrate retains strict size limit");
        var service = new PreviewService();
        try
        {
            string reference = await service.Reference(source, dual, dual.Audio[1], CancellationToken.None);
            string expected = await Engine.Run("ffmpeg.exe", "-v error -i " + Engine.Q(source) + " -map 0:" + dual.Audio[1] + " -c copy -f hash -hash sha256 -", CancellationToken.None);
            string actual = await Engine.Run("ffmpeg.exe", "-v error -i " + Engine.Q(reference) + " -map 0:a:0 -c copy -f hash -hash sha256 -", CancellationToken.None);
            Assert(actual == expected, "reference contains exactly selected 880Hz AAC packets");
            string first = await service.Reference(source, dual, dual.Audio[0], CancellationToken.None);
            string firstHash = await Engine.Run("ffmpeg.exe", "-v error -i " + Engine.Q(first) + " -map 0:a:0 -c copy -f hash -hash sha256 -", CancellationToken.None);
            Assert(firstHash != actual, "references do not mix audio choices");
            string audioResult = Path.Combine(folder, "selected-audio.mp4");
            var audioPlan = Engine.Make(dual, 0, dual.Duration, false, 360, 30, 24, 0);
            await Engine.Encode(source, audioResult, dual, audioPlan, 0, audioPlan.Duration, dual.Audio[1], CancellationToken.None, (s, v) => { });
            string pcm = Path.Combine(folder, "selected-audio.f32");
            await Engine.Run("ffmpeg.exe", "-v error -y -i " + Engine.Q(audioResult) + " -vn -ac 1 -ar 8000 -f f32le " + Engine.Q(pcm), CancellationToken.None);
            byte[] samples = File.ReadAllBytes(pcm);
            Assert(TonePower(samples, 880) > TonePower(samples, 440) * 100, "encoded preview preserves selected 880Hz audio");
            Reject(() => Engine.AudioMap(dual, dual.Audio[0], dual.Audio[0]), "mix rejects duplicate streams");
            Reject(() => Engine.AudioMap(dual, dual.Audio[0], 999), "mix rejects missing stream");
            string mixedReference = await service.Reference(source, dual, dual.Audio[0], CancellationToken.None, dual.Audio[1]);
            var mixedInfo = await Engine.Probe(mixedReference, CancellationToken.None);
            Assert(mixedInfo.Audio.Count == 1 && Math.Abs(mixedInfo.Duration-dual.Duration) < .1, "mixed reference has one audio stream and full duration");
            string mixedPcm = Path.Combine(folder, "mixed.f32");
            await Engine.Run("ffmpeg.exe", "-v error -y -i " + Engine.Q(mixedReference) + " -vn -ac 1 -ar 8000 -f f32le " + Engine.Q(mixedPcm), CancellationToken.None);
            byte[] mixedSamples = File.ReadAllBytes(mixedPcm);
            double power440 = TonePower(mixedSamples, 440), power880 = TonePower(mixedSamples, 880);
            Assert(power440 > TonePower(mixedSamples, 1200)*100 && power880 > TonePower(mixedSamples, 1200)*100 && power440/power880 > .8 && power440/power880 < 1.25, "mixed original contains both tones with equal contribution");
            Assert(power880 / TonePower(samples,880) > .15 && power880 / TonePower(samples,880) < .35, "mixed audio normalizes gain instead of summing at full volume");
            string originalVideoHash = await Engine.Run("ffmpeg.exe", "-v error -i " + Engine.Q(source) + " -map 0:v -c copy -f hash -hash sha256 -", CancellationToken.None);
            string mixedVideoHash = await Engine.Run("ffmpeg.exe", "-v error -i " + Engine.Q(mixedReference) + " -map 0:v -c copy -f hash -hash sha256 -", CancellationToken.None);
            Assert(originalVideoHash == mixedVideoHash && mixedReference != first && mixedReference != reference, "mixed original preserves video packets and separate cache key");
            string mixedResult = Path.Combine(folder, "mixed-trim-strict.mp4");
            var mixedPlan = Engine.Make(dual, .5, 2, true, 360, 30, 24, 0);
            await Engine.Encode(source, mixedResult, dual, mixedPlan, .5, mixedPlan.Duration, dual.Audio[0], CancellationToken.None, (s,v)=>{}, dual.Audio[1]);
            var mixedResultInfo = await Engine.Probe(mixedResult, CancellationToken.None);
            Assert(mixedResultInfo.Audio.Count == 1 && Math.Abs(mixedResultInfo.Duration-1.5)<.1 && new FileInfo(mixedResult).Length<20000000, "strict trimmed export mixes to one audio stream under limit");
            await Engine.Run("ffmpeg.exe", "-v error -y -i " + Engine.Q(mixedResult) + " -vn -ac 1 -ar 8000 -f f32le " + Engine.Q(mixedPcm), CancellationToken.None);
            mixedSamples = File.ReadAllBytes(mixedPcm);
            Assert(TonePower(mixedSamples,440)>TonePower(mixedSamples,1200)*100 && TonePower(mixedSamples,880)>TonePower(mixedSamples,1200)*100, "trimmed encoded mix retains both sounds");
            string channels = await Engine.Run("ffprobe.exe", "-v error -select_streams a:0 -show_entries stream=channels -of csv=p=0 " + Engine.Q(mixedResult), CancellationToken.None);
            Assert(channels.Trim()=="2", "mixed export is stereo");
            string unequal = Path.Combine(folder,"unequal-tracks.mp4");
            await Engine.Run("ffmpeg.exe", "-v error -y -f lavfi -i testsrc2=size=320x180:rate=30:duration=3 -f lavfi -i sine=frequency=440:duration=3 -f lavfi -i sine=frequency=880:duration=1 -map 0:v -map 1:a -map 2:a -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac " + Engine.Q(unequal), CancellationToken.None);
            var unequalInfo = await Engine.Probe(unequal,CancellationToken.None);
            string unequalMix = await service.Reference(unequal,unequalInfo,unequalInfo.Audio[0],CancellationToken.None,unequalInfo.Audio[1]);
            var unequalMixedInfo = await Engine.Probe(unequalMix,CancellationToken.None);
            await Engine.Run("ffmpeg.exe", "-v error -y -ss 2 -i " + Engine.Q(unequalMix) + " -vn -ac 1 -ar 8000 -f f32le " + Engine.Q(mixedPcm), CancellationToken.None);
            mixedSamples=File.ReadAllBytes(mixedPcm);
            Assert(Math.Abs(unequalMixedInfo.Duration-3)<.1 && TonePower(mixedSamples,440)>TonePower(mixedSamples,880)*100, "shorter track does not truncate mix or lose longer track tail");
            Reject(()=>Engine.AudioMap(dual,dual.Audio[0],dual.Audio[1],Double.NaN,1),"nonfinite gain rejected");
            Reject(()=>Engine.AudioMap(dual,dual.Audio[0],dual.Audio[1],-1,1),"negative gain rejected");
            Reject(()=>Engine.Make(dual,0,3,true,0,0,24,0,99999),"invalid custom size limit rejected");
            string weighted=await service.Reference(source,dual,dual.Audio[0],CancellationToken.None,dual.Audio[1],.25,1);
            await Engine.Run("ffmpeg.exe","-v error -y -i "+Engine.Q(weighted)+" -vn -ac 1 -ar 8000 -f f32le "+Engine.Q(mixedPcm),CancellationToken.None);
            mixedSamples=File.ReadAllBytes(mixedPcm);
            double balance=TonePower(mixedSamples,440)/TonePower(mixedSamples,880);
            Assert(balance>.04&&balance<.09 && weighted!=mixedReference,"independent gains change tone balance and reference cache");
            double fullPeak=await Engine.Peak(source,dual,0,1,dual.Audio[0],-1,CancellationToken.None);
            double halfPeak=await Engine.Peak(source,dual,0,1,dual.Audio[0],-1,CancellationToken.None,.5);
            Assert(Math.Abs(fullPeak-halfPeak-6.02)<.3,"peak meter measures six dB reduction at half amplitude");
            Assert(Double.IsNegativeInfinity(await Engine.Peak(source,dual,0,1,dual.Audio[0],-1,CancellationToken.None,0)),"zero gain produces measured silence");
            string loud=Path.Combine(folder,"loud.mkv");
            await Engine.Run("ffmpeg.exe","-v error -y -f lavfi -i testsrc2=size=160x90:rate=30:duration=1 -f lavfi -i "+Engine.Q("sine=frequency=440:duration=1,volume=7.5")+" -map 0:v -map 1:a -c:v libx264 -preset ultrafast -c:a pcm_f32le "+Engine.Q(loud),CancellationToken.None);
            var loudInfo=await Engine.Probe(loud,CancellationToken.None);
            Assert(await Engine.Peak(loud,loudInfo,0,1,loudInfo.Audio[0],-1,CancellationToken.None,2)>=0,"meter detects overload before limiter");
            string limited=await service.Reference(loud,loudInfo,loudInfo.Audio[0],CancellationToken.None,-1,2);
            await Engine.Run("ffmpeg.exe","-v error -y -i "+Engine.Q(limited)+" -vn -ac 1 -ar 8000 -f f32le "+Engine.Q(mixedPcm),CancellationToken.None);
            byte[] limitedSamples=File.ReadAllBytes(mixedPcm);double maximum=0;
            for(int q=0;q+4<=limitedSamples.Length;q+=4)maximum=Math.Max(maximum,Math.Abs(BitConverter.ToSingle(limitedSamples,q)));
            Assert(maximum>.8&&maximum<=1.02,"limiter contains boosted audio peak after AAC decoding");
            string custom=Path.Combine(folder,"custom-limit.mp4");var customPlan=Engine.Make(dual,0,3,true,0,0,24,0,200000);
            await Engine.Encode(source,custom,dual,customPlan,0,3,dual.Audio[0],CancellationToken.None,(s,v)=>{},dual.Audio[1],.25,1);
            Assert(new FileInfo(custom).Length<200000 && customPlan.LimitBytes==200000,"custom 0.2MB strict limit actually enforced");
            await Engine.Run("ffmpeg.exe","-v error -y -i "+Engine.Q(custom)+" -vn -ac 1 -ar 8000 -f f32le "+Engine.Q(mixedPcm),CancellationToken.None);mixedSamples=File.ReadAllBytes(mixedPcm);
            balance=TonePower(mixedSamples,440)/TonePower(mixedSamples,880);
            Assert(balance>.03&&balance<.1,"weighted gains preserved in actual strict export");
            string keySource=Path.Combine(folder,"keyframes.mp4");
            await Engine.Run("ffmpeg.exe","-v error -y -f lavfi -i testsrc2=size=320x180:rate=30:duration=6 -f lavfi -i sine=frequency=440:duration=6 -f lavfi -i sine=frequency=880:duration=6 -map 0:v -map 1:a -map 2:a -c:v libx264 -preset ultrafast -g 30 -keyint_min 30 -sc_threshold 0 -bf 0 -c:a aac "+Engine.Q(keySource),CancellationToken.None);
            var keyInfo=await Engine.Probe(keySource,CancellationToken.None);var range=await Engine.SnapCut(keySource,keyInfo,1.2,2.2,CancellationToken.None);
            Assert(Math.Abs(range.Start-1)<.01&&Math.Abs(range.End-3)<.01,"fast cut expands only to neighbouring keyframes");
            string cut=Path.Combine(folder,"stream-copy.mp4");await Engine.FastCut(keySource,cut,keyInfo,range,CancellationToken.None);
            var cutInfo=await Engine.Probe(cut,CancellationToken.None);
            Assert(cutInfo.Audio.Count==2&&Math.Abs(cutInfo.Duration-2)<.2,"fast cut preserves both original audio streams and duration");
            string cutPackets=await Engine.Run("ffprobe.exe","-v error -select_streams v:0 -show_packets -show_data_hash sha256 -show_entries packet=data_hash -of csv=p=0 "+Engine.Q(cut),CancellationToken.None);
            string sourcePackets=await Engine.Run("ffprobe.exe","-v error -select_streams v:0 -show_packets -show_data_hash sha256 -show_entries packet=data_hash -of csv=p=0 "+Engine.Q(keySource),CancellationToken.None);
            Assert(cutPackets.Trim().Length>0&&sourcePackets.Contains(cutPackets.Trim()),"fast cut video packet bytes are unchanged");
            string protectedCut=Path.Combine(folder,"too-large-copy.mp4");bool refused=false;try{await Engine.FastCut(keySource,protectedCut,keyInfo,range,CancellationToken.None,100);}catch{refused=true;}
            Assert(refused&&!File.Exists(protectedCut),"fast cut honours size limit without publishing oversized result");
            string fullCopy=Path.Combine(folder,"whole-copy.mp4");await Engine.FastCut(keySource,fullCopy,keyInfo,new CutRange{Start=0,End=keyInfo.Duration},CancellationToken.None);
            Assert(Convert.ToBase64String(File.ReadAllBytes(fullCopy))==Convert.ToBase64String(File.ReadAllBytes(keySource)),"whole original copy remains byte identical");
            using(var cancelled=new CancellationTokenSource())
            {
                cancelled.Cancel();string cancelledPath=Path.Combine(folder,"cancelled-copy.mp4");bool stopped=false;
                try{await Engine.FastCut(keySource,cancelledPath,keyInfo,new CutRange{Start=0,End=keyInfo.Duration},cancelled.Token);}catch(OperationCanceledException){stopped=true;}
                Assert(stopped&&!File.Exists(cancelledPath),"cancelled fast copy leaves no published result");
            }
            var preview = new PreviewState { After = source, Original = reference, Revision = state.Revision, Key = "settings", Start = 1, Duration = 2 };
            Assert(preview.Current(state, "settings"), "current preview accepted");
            Assert(!preview.Current(state, "changed-quality"), "changed parameters invalidate preview");
            state.Revision++; Assert(!preview.Current(state, "settings"), "trim revision invalidates preview");
            Assert(preview.Clamp(0) == 1 && preview.Clamp(8) < 3, "preview absolute coordinates bounded");
            using (var cancel = new CancellationTokenSource())
            {
                cancel.CancelAfter(30); bool canceled = false;
                try { await service.Thumbnails(source, dual, cancel.Token); } catch (OperationCanceledException) { canceled = true; }
                Assert(canceled, "thumbnail decoding cancellation");
            }
        }
        finally { service.Clean(); }
        string rotated = Path.Combine(folder, "поворот90.mp4");
        await Engine.Run("ffmpeg.exe", "-v error -y -display_rotation:v:0 90 -i " + Engine.Q(source) + " -map 0:v -an -c copy " + Engine.Q(rotated), CancellationToken.None);
        var r = await Engine.Probe(rotated, CancellationToken.None);
        Assert(r.Width == 360 && r.Height == 640, "display matrix dimensions");
        var rotatedService = new PreviewService();
        try
        {
            string viewingCopy = await rotatedService.Reference(rotated, r, -1, CancellationToken.None);
            var viewingInfo = await Engine.Probe(viewingCopy, CancellationToken.None);
            Assert(viewingInfo.Width == 360 && viewingInfo.Height == 640 && viewingInfo.Rotation == 0, "rotation normalized for Windows playback");
        }
        finally { rotatedService.Clean(); }
        var plan = Engine.Make(r, 0, r.Duration, false, 0, 0, 24, 0);
        string result = Path.Combine(folder, "вертикальный результат.mp4");
        await Engine.Encode(rotated, result, r, plan, 0, plan.Duration, -1, CancellationToken.None, (s, v) => { });
        var check = await Engine.Probe(result, CancellationToken.None);
        Assert(check.Width == 360 && check.Height == 640 && check.Audio.Count == 0, "portrait original resolution and no-audio export");
        var silentService = new PreviewService();
        try
        {
            string view = await silentService.Reference(result, check, -1, CancellationToken.None);
            var viewInfo = await Engine.Probe(view, CancellationToken.None);
            string rawHash = await Engine.Run("ffmpeg.exe", "-v error -i " + Engine.Q(result) + " -map 0:v -c copy -f hash -hash sha256 -", CancellationToken.None);
            string viewHash = await Engine.Run("ffmpeg.exe", "-v error -i " + Engine.Q(view) + " -map 0:v -c copy -f hash -hash sha256 -", CancellationToken.None);
            Assert(viewInfo.Audio.Count == 1 && rawHash == viewHash, "view-only silence preserves encoded video bit-for-bit");
        }
        finally { silentService.Clean(); }
        Console.WriteLine("Regression checks passed: " + count);
    }
}

