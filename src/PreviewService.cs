using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class PreviewService
{
    public readonly string Cache = Path.Combine(Path.GetTempPath(), "VideoCompressor-" + Guid.NewGuid());
    readonly Dictionary<string, IList<ImageSource>> thumbnails = new Dictionary<string, IList<ImageSource>>();

    public PreviewService() { Directory.CreateDirectory(Cache); }
    public static string Hash(string key)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(key))).Replace("-", "");
    }
    public static string Identity(string path) { return path + "|" + new FileInfo(path).Length + "|" + File.GetLastWriteTimeUtc(path).Ticks; }

    public async Task<IList<ImageSource>> Thumbnails(string path, Video video, CancellationToken ct)
    {
        string key = Hash(Identity(path));
        IList<ImageSource> found;
        if (thumbnails.TryGetValue(key, out found)) return found;
        var frames = new List<ImageSource>();
        for (int i = 0; i < 12; i++)
        {
            ct.ThrowIfCancellationRequested();
            string target = Path.Combine(Cache, key + "-" + i + ".jpg");
            double position = Math.Min(video.Duration - .04, video.Duration * (i + .5) / 12);
            if (!File.Exists(target))
            {
                string temporary = target + "." + Guid.NewGuid() + ".jpg";
                try
                {
                    await Engine.Run("ffmpeg.exe", "-v error -y -ss " + Engine.N(position) + " -i " + Engine.Q(path) +
                        " -frames:v 1 -vf scale=160:-2 -q:v 4 " + Engine.Q(temporary), ct);
                    ct.ThrowIfCancellationRequested();
                    File.Move(temporary, target);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            ct.ThrowIfCancellationRequested();
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.UriSource = new Uri(target); image.EndInit(); image.Freeze();
            frames.Add(image);
        }
        if (thumbnails.Count >= 3) thumbnails.Clear();
        thumbnails[key] = frames;
        return frames;
    }

    // MediaElement cannot select an arbitrary source audio track reliably.
    // A stream-copy reference has precisely one explicitly selected audio track.
    public async Task<string> Reference(string source, Video video, int audio, CancellationToken ct, int mixAudio = -1,double gain=1,double mixGain=1)
    {
        string audioMap = Engine.AudioMap(video, audio, mixAudio,gain,mixGain);
        bool normalizeRotation = video.Rotation != 0;
        bool silentPlaybackTrack = video.Audio.Count == 0;
        if (video.Audio.Count == 1 && audio >= 0 && !normalizeRotation && gain==1) return source;
        string target = Path.Combine(Cache, "reference-" + Hash(Identity(source) + "|audio=" + audio + "|mix=" + mixAudio + "|gain="+Engine.N(gain)+"|gain2="+Engine.N(mixGain)+"|mix-v2" + (normalizeRotation ? "-rotation-v1" : "") + (silentPlaybackTrack ? "-silent-view-v1" : "")) + ".mp4");
        if (File.Exists(target)) return target;
        string temp = target + "." + Guid.NewGuid() + ".partial.mp4";
        try
        {
            await Engine.Run("ffmpeg.exe", "-v error -y -i " + Engine.Q(source) +
                (silentPlaybackTrack ? " -f lavfi -i anullsrc=r=48000:cl=stereo" : "") + " -map 0:v:0 " +
                (silentPlaybackTrack ? "-map 1:a:0 -shortest -t " + Engine.N(video.Duration) : audioMap) +
                (normalizeRotation ? " -c:v libx264 -preset veryfast -crf 14 -pix_fmt yuv420p -c:a aac -b:a 192k -map_metadata -1" : silentPlaybackTrack ? " -c:v copy -c:a aac -b:a 64k" : mixAudio >= 0 || gain!=1 ? " -c:v copy -c:a aac -b:a 192k -ac 2" : " -c copy") +
                (mixAudio >= 0 ? " -t " + Engine.N(video.Duration) : "") +
                " -movflags +faststart " + Engine.Q(temp), ct);
            var check = await Engine.Probe(temp, ct);
            if (check.Audio.Count != (silentPlaybackTrack ? 1 : audio < 0 ? 0 : 1)) throw new Exception("Не удалось подготовить выбранную звуковую дорожку.");
            if (normalizeRotation && (check.Width != video.Width || check.Height != video.Height || check.Rotation != 0))
                throw new Exception("Не удалось подготовить правильную ориентацию для просмотра.");
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(target)) File.Move(temp, target);
            return target;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void Clean() { try { Directory.Delete(Cache, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}
