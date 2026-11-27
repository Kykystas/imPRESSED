using System;
using System.IO;
class Preferences
{
    public int Mode = 1, Quality = 1, Resolution, Fps, Bitrate;
    public string Folder = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    public bool Muted;
    public double LimitMB=20;
    public string Language="ru";
    public int AudioBitrate=96;
    public static string PathName = Environment.GetEnvironmentVariable("VC_SETTINGS_PATH") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoCompressor", "settings.txt");

    static int Index(string[] lines, int line, int count, int fallback)
    {
        int n;
        return lines.Length > line && Int32.TryParse(lines[line], out n) && n >= 0 && n < count ? n : fallback;
    }

    public static Preferences Read(string path)
    {
        var p = new Preferences();
        try
        {
            var lines = File.ReadAllLines(path);
            if (lines.Length > 0 && Directory.Exists(lines[0])) p.Folder = lines[0];
            p.Mode = Index(lines, 1, 2, 1);
            p.Quality = Index(lines, 2, 3, 1);
            p.Resolution = Index(lines, 3, 7, 0);
            p.Fps = Index(lines, 4, 4, 0);
            p.Bitrate = Index(lines, 5, 200001, 0);
            p.Muted = lines.Length > 6 && lines[6] == "1";
            double limit;
            if(lines.Length>7 && Double.TryParse(lines[7],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out limit) && TimeText.Finite(limit) && limit>=.1 && limit<=10000)p.LimitMB=limit;
            if(lines.Length>8 && lines[8]=="en")p.Language="en";
            int audio;
            if(lines.Length>9&&Int32.TryParse(lines[9],out audio)&&Array.IndexOf(new[]{64,96,128,192,256,320},audio)>=0)p.AudioBitrate=audio;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return p;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName));
        string tmp = PathName + "." + Guid.NewGuid() + ".tmp";
        File.WriteAllLines(tmp, new[] {Folder, Mode.ToString(), Quality.ToString(), Resolution.ToString(), Fps.ToString(), Bitrate.ToString(), Muted ? "1" : "0",LimitMB.ToString(System.Globalization.CultureInfo.InvariantCulture),Language,AudioBitrate.ToString()});
        if (File.Exists(PathName)) File.Replace(tmp, PathName, null); else File.Move(tmp, PathName);
    }
}



