using System;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
class Entry
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--check")
        {
            try 
            {
                Check(args).GetAwaiter().GetResult();
            }
            catch (Exception ex) 
            {
                File.WriteAllText(args[2] + ".error.txt", ex.ToString());
                Environment.ExitCode = 1;
            }
            return;
        }
        // WPF hardware rendering can lose its surface after a game, display change or long idle.
        // Use the CPU compositor before creating any window, including the video surface.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new Application();
        L.Initialize();
        var window = new PlayerWindow();
        if (args.Length > 0) window.Loaded += async (s, e) => await window.OpenInputs(args);
        app.Run(window);
    }
    static async Task Check(string[] args)
    {
        var i = await Engine.Probe(args[1], CancellationToken.None);
        double start = args.Length > 3 ? Double.Parse(args[3], CultureInfo.InvariantCulture) : 0;
        double end = args.Length > 4 ? Double.Parse(args[4], CultureInfo.InvariantCulture) : i.Duration;
        var p = Engine.Make(i, start, end, true, 0, 0, 24, 0);
        var watch = Stopwatch.StartNew();
        await Engine.Encode(args[1], args[2], i, p, start, p.Duration, i.Audio.Count > 0 ? i.Audio[0] : -1, CancellationToken.None, (s, v) => 
        {
        }
        );
        File.WriteAllText(args[2] + ".report.txt", "bytes=" + new FileInfo(args[2]).Length + "\nseconds=" + watch.Elapsed.TotalSeconds + "\n" + (await Engine.Probe(args[2], CancellationToken.None)).Raw);
    }
}
