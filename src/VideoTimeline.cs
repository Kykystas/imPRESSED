using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Automation;

// One absolute time coordinate for playback, selection and preview range.
class VideoTimeline : FrameworkElement
{
    public double Duration, Position, Start, End;
    public double SampleStart = -1, SampleEnd = -1;
    public IList<ImageSource> Frames = new List<ImageSource>();
    public Action<double> Seek;
    public Action<bool, double> Boundary;
    public Action DragFinished;
    public bool Dragging { get { return drag != 0; } }
    int drag; // 1 playhead, 2 start, 3 end
    const double Inset = 14;
    double WidthOfTrack { get { return Math.Max(1, ActualWidth - Inset * 2); } }

    public VideoTimeline()
    {
        Height = 116;
        Focusable = true;
        Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, "Шкала видео");
        AutomationProperties.SetAutomationId(this, "VideoTimeline");
        AutomationProperties.SetHelpText(this, "Шкала в координатах исходного видео. Красные ручки задают обрезку, светлая линия задаёт позицию.");
        ToolTip = "Щелчок — перемотка. Красные ручки — обрезка. Стрелки — перемотка, Shift — шаг 5 секунд.";
    }

    public double TimeAt(double x) { return Math.Max(0, Math.Min(Duration, (x - Inset) / WidthOfTrack * Duration)); }
    public double XAt(double time) { return Inset + (Duration > 0 ? time / Duration : 0) * WidthOfTrack; }

    public void Refresh()
    {
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        // The transparent surface makes every blank part of the ruler clickable.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        double width = WidthOfTrack;
        var body = new Rect(Inset, 30, width, 60);
        dc.DrawRoundedRectangle(AppTheme.Surface, null, body, 8, 8);
        if (Duration <= 0) { Text(dc, "Откройте видео — здесь появятся кадры", Inset + 14, 51, AppTheme.Muted); return; }
        if (Frames.Count > 0)
        {
            dc.PushClip(new RectangleGeometry(body, 8, 8));
            for (int i = 0; i < Frames.Count; i++)
                dc.DrawRectangle(new ImageBrush(Frames[i]) { Stretch = Stretch.UniformToFill }, null, new Rect(Inset + width * i / Frames.Count, 30, width / Frames.Count + 1, 60));
            dc.Pop();
        }
        var shadow = new SolidColorBrush(Color.FromArgb(175, 15, 19, 25));
        dc.DrawRectangle(shadow, null, new Rect(Inset, 30, Math.Max(0, XAt(Start) - Inset), 60));
        dc.DrawRectangle(shadow, null, new Rect(XAt(End), 30, Math.Max(0, Inset + width - XAt(End)), 60));
        var trimAccent = AppTheme.Accent;
        dc.DrawRectangle(null, new Pen(trimAccent, 3), new Rect(XAt(Start), 30, Math.Max(0, XAt(End) - XAt(Start)), 60));
        if (SampleStart >= 0)
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(45, 242, 62, 83)), new Pen(AppTheme.Accent, 2), new Rect(XAt(SampleStart), 27, Math.Max(1, XAt(SampleEnd) - XAt(SampleStart)), 66));
        foreach (double x in new[] { XAt(Start), XAt(End) })
        {
            dc.DrawRoundedRectangle(trimAccent, null, new Rect(x - 7, 27, 14, 66), 4, 4);
            dc.DrawLine(new Pen(Brushes.White, 2), new Point(x - 2, 49), new Point(x - 2, 70));
            dc.DrawLine(new Pen(Brushes.White, 2), new Point(x + 2, 49), new Point(x + 2, 70));
        }
        int divisions = Math.Max(2, (int)(width / 100));
        double step = NiceStep(Duration / divisions);
        for (double t = 0; t < Duration + .001; t += step)
        {
            double x = XAt(t);
            dc.DrawLine(new Pen(AppTheme.Muted, 1), new Point(x, 18), new Point(x, 25));
            Text(dc, step < 1 ? TimeText.Format(t) : TimeText.Format(t).Split('.')[0], Math.Min(ActualWidth - 65, x), 0, AppTheme.Muted);
        }
        double playX = XAt(Position);
        dc.DrawLine(new Pen(AppTheme.Background, 5), new Point(playX, 23), new Point(playX, 98));
        dc.DrawLine(new Pen(AppTheme.Ink, 2), new Point(playX, 23), new Point(playX, 98));
        dc.DrawRoundedRectangle(AppTheme.Ink, null, new Rect(playX - 5, 20, 10, 10), 2, 2);
        Text(dc, "НАЧАЛО", Math.Max(Inset, XAt(Start) - 22), 98, AppTheme.Accent);
        Text(dc, "КОНЕЦ", Math.Min(ActualWidth - 48, XAt(End) - 20), 98, AppTheme.Accent);
    }

    static double NiceStep(double n)
    {
        foreach (double s in new[] {.1, .25, .5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600}) if (s >= n) return s;
        return Math.Ceiling(n / 600) * 600;
    }
    void Text(DrawingContext dc, string text, double x, double y, Brush color)
    {
        dc.DrawText(new FormattedText(L.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, color, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Duration <= 0 || !IsEnabled) return;
        Focus();
        Point p = e.GetPosition(this);
        // Only the trim handle body is a trim target; clicking the ruler always seeks.
        drag = p.Y >= 27 && p.Y <= 93 && Math.Abs(p.X - XAt(Start)) <= 13 ? 2 :
            p.Y >= 27 && p.Y <= 93 && Math.Abs(p.X - XAt(End)) <= 13 ? 3 : 1;
        CaptureMouse();
        Apply(p.X);
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Dragging && IsMouseCaptured) Apply(e.GetPosition(this).X);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!Dragging) return;
        Apply(e.GetPosition(this).X);
        drag = 0;
        ReleaseMouseCapture();
        if (DragFinished != null) DragFinished();
        e.Handled = true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (Dragging) { drag = 0; if (DragFinished != null) DragFinished(); }
        base.OnLostMouseCapture(e);
    }
    void Apply(double x)
    {
        double t = TimeAt(x);
        if (drag == 1 && Seek != null) Seek(t);
        else if (Boundary != null) Boundary(drag == 2, t);
    }
    protected override AutomationPeer OnCreateAutomationPeer() { return new TimelinePeer(this); }
    class TimelinePeer : FrameworkElementAutomationPeer, IRangeValueProvider, IValueProvider
    {
        VideoTimeline Timeline { get { return (VideoTimeline)Owner; } }
        public TimelinePeer(VideoTimeline t) : base(t) { }
        protected override string GetClassNameCore() { return "VideoTimeline"; }
        protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Slider; }
        public override object GetPattern(PatternInterface p) { return p == PatternInterface.RangeValue || p == PatternInterface.Value ? this : base.GetPattern(p); }
        string IValueProvider.Value { get { return Engine.N(Timeline.Position); } }
        void IValueProvider.SetValue(string text)
        {
            double value;
            if (!Double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !TimeText.Finite(value))
                throw new ArgumentException("Некорректная позиция");
            SetValue(value);
        }
        public bool IsReadOnly { get { return !Timeline.IsEnabled; } }
        public double LargeChange { get { return 5; } }
        public double SmallChange { get { return 1; } }
        public double Maximum { get { return Timeline.Duration; } }
        public double Minimum { get { return 0; } }
        public double Value { get { return Timeline.Position; } }
        public void SetValue(double value) { if (!IsReadOnly && Timeline.Seek != null) Timeline.Seek(value); }
    }
}

