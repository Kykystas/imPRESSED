using System;
using System.Globalization;
using System.IO;

static class TimeText
{
    public static string Format(double seconds)
    {
        var t = TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, seconds) * 1000));
        return ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00") + "." + t.Milliseconds.ToString("000");
    }

    public static bool Parse(string text, out double value)
    {
        value = 0;
        if (String.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3) return false;
        double total = 0;
        for (int index = 0; index < parts.Length; index++)
        {
            string part = parts[index];
            double n;
            if (!Double.TryParse(part, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out n) || !Finite(n) || n < 0) return false;
            if (parts.Length > 1 && index > 0 && n >= 60) return false;
            total = total * 60 + n;
        }
        value = total;
        return Finite(value);
    }

    public static bool Finite(double n) { return !Double.IsNaN(n) && !Double.IsInfinity(n); }
}

class VideoState
{
    public string Source;
    public Video Info;
    public double Start, End, Position;
    public int Revision;

    public void SetPosition(double time)
    {
        if (!TimeText.Finite(time)) return;
        Position = Math.Max(0, Math.Min(Info.Duration, time));
    }

    public void SetBoundary(bool start, double time)
    {
        if (!TimeText.Finite(time) || Info.Duration < .1) return;
        if (start) SetRange(Math.Max(0, Math.Min(End - .1, time)), End);
        else SetRange(Start, Math.Min(Info.Duration, Math.Max(Start + .1, time)));
    }

    public void SetRange(double start, double end)
    {
        // The displayed end is rounded to milliseconds; normalize its maximum
        // half-millisecond presentation error back to the actual media end.
        if (!TimeText.Finite(start) || !TimeText.Finite(end) || start < 0 || end > Info.Duration + .000501)
            throw new ArgumentException("Границы должны находиться в пределах видео.");
        double actualEnd = Math.Min(Info.Duration, end);
        if (actualEnd - start < .1 - .000001) throw new ArgumentException("Минимальная длительность — 0,1 с.");
        Start = start; End = actualEnd;
        Revision++;
    }
}

class PreviewState
{
    public string After, Original, Key, Description;
    public double Start, Duration;
    public int Revision;
    public bool Current(VideoState state, string key)
    {
        return state != null && Revision == state.Revision && Key == key && File.Exists(After) && File.Exists(Original);
    }
    public double Clamp(double time) { return Math.Max(Start, Math.Min(Start + Duration - .04, time)); }
}


