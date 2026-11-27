using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

partial class PlayerWindow : Window
{
    sealed class AudioChoice
    {
        public int Primary, Secondary = -1;
        public string Label;
        public override string ToString() { return Label; }
    }
    readonly MediaElement player = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform };
    readonly Image still = new Image { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    readonly Border stillSurface = new Border { Background = Brushes.Black, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    readonly VideoTimeline timeline = new VideoTimeline();
    readonly TextBlock fileName = Text("Откройте видео", 21), positionText = Text("00:00.000 / 00:00.000"), selectionText = Text(""), status = Text("Готово к открытию файла"), estimate = Text(""), comparisonText = Text("Проба ещё не создана"), propertyText = Text("");
    readonly TextBox startBox = new TextBox(), endBox = new TextBox(), bitrateBox = new TextBox();
    readonly TextBlock startError = Error(), endError = Error(), bitrateError = Error();
    readonly ComboBox mode = new ComboBox(), quality = new ComboBox(), resolution = new ComboBox(), fps = new ComboBox(), audio = new ComboBox();
    Button playButton, originalButton, afterButton, previewButton, exportButton, cancelButton, openResultButton, folderButton, estimateButton, muteButton;
    readonly ProgressBar progress = new ProgressBar { Height = 5, Maximum = 100, Margin = new Thickness(0, 8, 0, 0) };
    readonly StackPanel settings = new StackPanel();
    readonly PreviewService service = new PreviewService();
    readonly Preferences preferences;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
    VideoState video;
    PreviewState sample;
    string reference, result;
    bool busy, loading, sync, valid, playing, showingAfter, opened, closing, shiftHeld;
    CancellationTokenSource operation, sourceJob, thumbnailJob, stillJob;
    Task thumbnailTask = Task.FromResult(0);
    double pendingSeek = Double.NaN, openingPosition;
    int mediaGeneration, mediaRetry;
    int referenceAudioIndex;
    bool openingPlay;
    DateTime lastSeek = DateTime.MinValue;

    static TextBlock Text(string value, double size = 13)
    {
        return new TextBlock { Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = AppTheme.Ink };
    }
    static TextBlock Error() { return new TextBlock { Foreground = AppTheme.Accent, FontSize = 11, TextWrapping = TextWrapping.Wrap }; }
    static void Id(DependencyObject control, string id) { AutomationProperties.SetAutomationId(control, id); }
    Button Button(string label, string id, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(3), Padding = new Thickness(12, 9, 12, 9) };
        Id(button, id);
        button.Click += (s, e) => { try { action(); } catch (Exception ex) { Message("Ошибка: " + ex.Message); } };
        return button;
    }
    void Message(string text) { status.Text = text; }

    public PlayerWindow()
    {
        Title = "imPRESSED"; AppTheme.DarkTitle(this);
        Width = 1320; Height = 900; MinWidth = 940; MinHeight = 780;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        Background = AppTheme.Background; Foreground = AppTheme.Ink;
        using (var stream = File.OpenRead(Path.Combine(Engine.Root, "Theme.xaml")))
            Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
        preferences = Preferences.Read(Preferences.PathName);
        L.SetLanguage(preferences.Language);
        player.IsMuted = preferences.Muted || Environment.GetEnvironmentVariable("VC_TEST_SILENT") == "1";
        if (Environment.GetEnvironmentVariable("VC_TEST_SILENT") == "1") { Left = -2000; Top = 160; }

        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Content = root;
        double uiScale; if (Double.TryParse(Environment.GetEnvironmentVariable("VC_UI_SCALE"), NumberStyles.Float, CultureInfo.InvariantCulture, out uiScale) && uiScale >= 1 && uiScale <= 1.5) { root.LayoutTransform = new ScaleTransform(uiScale, uiScale); Width *= uiScale; Height *= uiScale; MinWidth *= uiScale; MinHeight *= uiScale; Left = -2460; Top = 20; }
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var open = Button("Открыть другое видео", "OpenFile", Choose);
        DockPanel.SetDock(open, Dock.Right); header.Children.Add(open);
        var language=L.LanguageBox();DockPanel.SetDock(language,Dock.Right);header.Children.Add(language);
        batchButton=Button("Сжать папку / файлы…","OpenBatch",()=>OpenBatch(new string[0]));DockPanel.SetDock(batchButton,Dock.Right);header.Children.Add(batchButton);
        var branding = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var appTitle = Text("imPRESSED", 19); appTitle.Foreground = AppTheme.Accent; appTitle.FontWeight = FontWeights.Bold; appTitle.Margin=new Thickness(0,0,18,0); branding.Children.Add(appTitle);
        fileName.Foreground = AppTheme.Muted; fileName.FontSize = 12;
        fileName.VerticalAlignment = VerticalAlignment.Center; fileName.TextTrimming = TextTrimming.CharacterEllipsis;
        fileName.TextWrapping = TextWrapping.NoWrap; branding.Children.Add(fileName); header.Children.Add(branding); root.Children.Add(header);

        var body = new Grid(); Grid.SetRow(body, 1); root.Children.Add(body);
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        var left = new Grid { Margin = new Thickness(0, 0, 20, 0) }; body.Children.Add(left);
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 180 });
        for (int i = 0; i < 4; i++) left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var screen = new Grid(); screen.Children.Add(player); stillSurface.Child = still; screen.Children.Add(stillSurface);
        var viewer = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(2), Child = screen, ClipToBounds = true };
        left.Children.Add(viewer);
        var transport = new WrapPanel { Margin = new Thickness(0, 9, 0, 3) };
        playButton = Button("▶ Воспроизвести", "PlayPause", TogglePlay); transport.Children.Add(playButton);
        originalButton = Button("Оригинал", "ShowOriginal", () => Compare(false)); transport.Children.Add(originalButton);
        afterButton = Button("После сжатия", "ShowAfter", () => Compare(true)); transport.Children.Add(afterButton);
        muteButton = Button("", "Mute", () =>
        {
            player.IsMuted = !player.IsMuted;
            UpdateMuteIcon();
        });
        muteButton.Width=44;muteButton.Height=38;muteButton.Padding=new Thickness(8,5,8,5);UpdateMuteIcon();transport.Children.Add(muteButton);
        Grid.SetRow(transport, 1); left.Children.Add(transport);
        comparisonText.Foreground = AppTheme.Muted; comparisonText.FontSize = 12; comparisonText.Margin = new Thickness(3, 0, 0, 4);
        Grid.SetRow(comparisonText, 2); left.Children.Add(comparisonText);
        Grid.SetRow(timeline, 3); left.Children.Add(timeline);
        var trim = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        trim.ColumnDefinitions.Add(new ColumnDefinition()); trim.ColumnDefinitions.Add(new ColumnDefinition());
        trim.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        trim.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        trim.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        trim.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        positionText.FontWeight = FontWeights.SemiBold; trim.Children.Add(positionText);
        Grid.SetColumn(selectionText, 1); trim.Children.Add(selectionText);
        var start = Field("Начало", startBox, startError, "TrimStart");
        var end = Field("Конец", endBox, endError, "TrimEnd");
        Grid.SetRow(start, 1); trim.Children.Add(start); Grid.SetRow(end, 1); Grid.SetColumn(end, 1); trim.Children.Add(end);
        var trimActions = new WrapPanel();
        trimActions.Children.Add(Button("Начало здесь", "StartHere", () => Boundary(true, video.Position)));
        trimActions.Children.Add(Button("Конец здесь", "EndHere", () => Boundary(false, video.Position)));
        trimActions.Children.Add(Button("Сбросить обрезку", "ResetTrim", () => { if (video != null) { video.Start = 0; video.End = video.Info.Duration; InvalidateSample(); SyncFields(); Validate(); } }));
        Grid.SetRow(trimActions, 2); Grid.SetColumnSpan(trimActions, 2); trim.Children.Add(trimActions);
        var hint = Text("Пробел: пауза · ← →: 1 с · Shift + ← →: 5 с · Home / End: края", 11);
        hint.Foreground = AppTheme.Muted; Grid.SetRow(hint, 3); Grid.SetColumnSpan(hint, 2); trim.Children.Add(hint);
        Grid.SetRow(trim, 4); left.Children.Add(trim);

        var card = new Border { Background = AppTheme.Surface, BorderBrush = AppTheme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2), Padding = new Thickness(20), Child = new ScrollViewer { Content = settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        Grid.SetColumn(card, 1); body.Children.Add(card);
        BuildSettings(card);

        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; footer.Children.Add(resultSummary); footer.Children.Add(status); footer.Children.Add(progress);
        footer.Children.Add(new TextBlock{Text="Vibecoded by Kykystas",FontSize=11,Foreground=AppTheme.Muted,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,5,0,0)});
        Grid.SetRow(footer, 2); root.Children.Add(footer);
        timeline.Seek = t => Seek(t, true);
        timeline.Boundary = Boundary;
        timeline.DragFinished = () => FlushSeek();
        startBox.TextChanged += (s, e) => { if (!sync) ApplyFields(); };
        endBox.TextChanged += (s, e) => { if (!sync) ApplyFields(); };
        foreach (var box in new[] { startBox, endBox }) box.LostKeyboardFocus += (s, e) => { if (valid) SyncFields(); };
        bitrateBox.TextChanged += (s, e) => { if (!sync) SettingsChanged(); };
        foreach (var box in new[] { mode, quality, resolution, fps }) box.SelectionChanged += (s, e) => { if (!sync) SettingsChanged(); };
        audio.SelectionChanged += async (s, e) => { if (!sync && video != null) { listening=0; UpdateAudioPanel(); await ChangeAudio(); } };
        player.MediaOpened += async (s, e) =>
        {
            if (closing || video == null || loading) return;
            int generation = mediaGeneration;
            opened = true; player.Position = TimeSpan.FromSeconds(openingPosition); player.Volume = openingPlay ? 1 : 0; player.Play();
            await Task.Delay(100);
            if (generation != mediaGeneration || closing) return;
            bool resume = openingPlay;
            if (resume)
            {
                if (stillJob != null) stillJob.Cancel();
                stillSurface.Visibility = Visibility.Collapsed;
            }
            if (!resume)
            {
                player.Pause();
                double absolute = video == null ? 0 : video.Position;
                player.Position = TimeSpan.FromSeconds(showingAfter && sample != null ? sample.Clamp(absolute) - sample.Start : absolute);
            }
            player.Volume = 1; playing = resume; if (mediaRetry > 0) Message("Просмотр готов."); UpdateTransport();
        };
        player.MediaEnded += (s, e) =>
        {
            playing = false; player.Pause();
            if (video != null) video.SetPosition(showingAfter && sample != null ? sample.Start + sample.Duration - .04 : video.Info.Duration);
            RequestStill(); UpdateTimeline(); UpdateTransport();
        };
        player.MediaFailed += async (s, e) =>
        {
            File.AppendAllText(Engine.Log, DateTime.Now + " MEDIA " + player.Source + " " + e.ErrorException + "\n");
            if (closing || video == null || loading) return;
            bool resume = playing;
            opened = false; playing = false; UpdateTransport();
            if (mediaRetry == 0 && player.Source != null)
            {
                // WPF's short-clip graph can fail on its first cold start.
                // Reopen the already validated, complete file once, never loop.
                mediaRetry++;
                int generation = mediaGeneration;
                Uri uri = player.Source;
                Message("Восстановление проигрывателя…"); player.Close();
                await Task.Delay(200);
                if (closing || generation != mediaGeneration || video == null) return;
                openingPosition = showingAfter && sample != null ? sample.Clamp(video.Position) - sample.Start : video.Position;
                openingPlay = resume; player.Volume = resume ? 1 : 0; player.Source = uri; player.Play();
                return;
            }
            Message("Ошибка воспроизведения. Этот формат не поддерживается проигрывателем Windows.");
        };
        timer.Tick += (s, e) => Tick(); timer.Start();
        PreviewKeyDown += Hotkey;
        EventHandler languageChanged=(s,e)=>{UpdateTimeline();UpdateControls();SaveSettings();};L.Changed+=languageChanged;Closed+=(s,e)=>L.Changed-=languageChanged;
        PreviewKeyUp += (s, e) => { if (e.Key == Key.LeftShift || e.Key == Key.RightShift) shiftHeld = false; };
        Deactivated += (s, e) => shiftHeld = false;
        AllowDrop = true;
        PreviewDragOver += (s, e) => { if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects = !busy && !loading && !audioPending ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;} };
        PreviewDrop += async (s, e) => { if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Handled=true;if(!busy&&!loading&&!audioPending)await OpenInputs((string[])e.Data.GetData(DataFormats.FileDrop));} };
        Closing += async (s, e) =>
        {
            if(batchWindow!=null&&batchWindow.Running){e.Cancel=true;batchWindow.Cancel();return;}
            if (busy || loading) { e.Cancel = true; if (sourceJob != null) sourceJob.Cancel(); if (operation != null) operation.Cancel(); Message("Отмена… Дождитесь завершения и закройте окно."); return; }
            if (!closing)
            {
                e.Cancel = true; closing = true;
                if (sourceJob != null) sourceJob.Cancel(); if (thumbnailJob != null) thumbnailJob.Cancel(); if (stillJob != null) stillJob.Cancel();
                player.Close(); timer.Stop(); SaveSettings();
                try { await thumbnailTask; } catch { }
                service.Clean(); Close();
            }
        };
        UpdateControls();
    }

    static StackPanel Field(string title, TextBox box, TextBlock error, string id)
    {
        var panel = new StackPanel { Margin = new Thickness(3, 6, 6, 3) };
        panel.Children.Add(Text(title, 11)); box.Margin = new Thickness(0, 4, 0, 0); box.MinWidth = 90;
        Id(box, id); AutomationProperties.SetName(box, title); panel.Children.Add(box); panel.Children.Add(error); return panel;
    }
    static void AddCombo(StackPanel panel, string label, ComboBox combo, string id, string[] items, int selected)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 14, 0, 6) });
        foreach (string item in items) combo.Items.Add(item);
        combo.SelectedIndex = selected; Id(combo, id); AutomationProperties.SetName(combo, label); panel.Children.Add(combo);
    }
    int SelectedAudio { get { var choice = audio.SelectedItem as AudioChoice; return choice == null ? -1 : choice.Primary; } }
    int SelectedMixAudio { get { var choice = audio.SelectedItem as AudioChoice; return choice == null ? -1 : choice.Secondary; } }
    Plan Plan()
    {
        int br;
        if (!Int32.TryParse(bitrateBox.Text, out br) || br < 0 || br > 200000) throw new Exception("Битрейт: целое число от 0 до 200000.");
        return Engine.Make(video.Info, video.Start, video.End, mode.SelectedIndex == 1,
            new[] { 0, 1440, 1080, 720, 480, 360, 240 }[resolution.SelectedIndex],
            new[] { 0, 60, 30, 24 }[fps.SelectedIndex], new[] { 20, 24, 28 }[quality.SelectedIndex], br,mode.SelectedIndex==1?LimitBytes:20000000,SelectedAudio<0?0:1,SelectedAudioBitrate);
    }
    string PreviewKey()
    {
        var p = Plan();
        return PreviewService.Hash(PreviewService.Identity(video.Source) + "|" + Engine.N(video.Start) + "|" + Engine.N(video.End) + "|" + p.Filter + "|" + p.Video + "|" + p.Audio + "|" + p.Crf + "|" + p.Strict + "|" + p.LimitBytes + "|" + SelectedAudio + "|mix=" + SelectedMixAudio+"|"+Engine.N(Gain)+"|"+Engine.N(MixGain));
    }
    void SettingsChanged() { if (video != null) { InvalidateSample(); Validate(); } UpdateControls(); }
    void InvalidateSample()
    {
        if (video == null) return;
        video.Revision++;
        if (showingAfter) SwitchSource(false, video.Position, playing);
        UpdateComparison();
    }
    void ApplyFields()
    {
        if (video == null) return;
        double a, b;
        bool okA = TimeText.Parse(startBox.Text, out a) && a < video.Info.Duration;
        bool okB = TimeText.Parse(endBox.Text, out b) && b <= video.Info.Duration + .000501;
        startError.Text = okA ? "" : "Введите время от 00:00.000 до конца видео";
        endError.Text = okB ? "" : "Введите время в пределах видео";
        double actualEnd = Math.Min(b, video.Info.Duration);
        if (okA && okB && actualEnd - a < .1 - .000001) endError.Text = "Конец должен быть позже начала минимум на 0,1 с";
        valid = okA && okB && actualEnd - a >= .1 - .000001;
        if (valid) { video.SetRange(a, b); InvalidateSample(); }
        Validate();
    }
    void Validate()
    {
        valid = video != null && startError.Text == "" && endError.Text == "";
        bitrateError.Text = "";
        limitError.Text="";
        if (valid)
        {
            try
            {
                var p = Plan();
                estimate.Text = p.Height + "p · " + p.Fps.ToString("0.###") + " кадров/с\n" +
                    (p.Strict ? "Ожидается около "+(p.LimitBytes*.95/1000000).ToString("0.###")+" МБ" : p.Video > 0 ? "Около " + ((p.Video + p.Audio) * p.Duration / 8000 * 1.02).ToString("0.0") + " МБ" : "Размер зависит от движения");
                estimate.ToolTip = p.Strict && p.Height < 720 ? "Мелкие детали станут менее чёткими. Сократите отрезок для лучшего качества." : "Оценка размера приблизительная; строгий лимит проверяется после экспорта.";
            }
            catch (Exception ex) { valid = false; if(mode.SelectedIndex==1)limitError.Text=ex.Message;else bitrateError.Text = ex.Message; estimate.Text = "Исправьте параметры"; }
        }
        UpdateTimeline(); UpdateControls();
    }
    void SyncFields()
    {
        if (video == null) return;
        sync = true; startBox.Text = TimeText.Format(video.Start); endBox.Text = TimeText.Format(video.End); sync = false;
        startError.Text = endError.Text = "";
        UpdateTimeline();
    }
    void Boundary(bool start, double time)
    {
        if (video == null || busy || loading) return;
        video.SetBoundary(start, time); InvalidateSample(); SyncFields(); Validate(); Seek(start ? video.Start : video.End, true);
    }
    void Seek(double position, bool user)
    {
        if (video == null || loading || busy) return;
        video.SetPosition(position);
        if (showingAfter && sample != null && (video.Position < sample.Start || video.Position >= sample.Start + sample.Duration)) SwitchSource(false, video.Position, playing);
        pendingSeek = video.Position;
        if (!timeline.Dragging || (DateTime.UtcNow - lastSeek).TotalMilliseconds >= 100) FlushSeek();
        if (!playing) RequestStill();
        UpdateTimeline();
    }
    async void RequestStill()
    {
        if (video == null || playing || closing) return;
        if (stillJob != null) stillJob.Cancel();
        var job = new CancellationTokenSource(); stillJob = job;
        var state = video;
        string path = showingAfter && sample != null ? sample.After : reference;
        if (String.IsNullOrEmpty(path)) return;
        double time = showingAfter && sample != null ? sample.Clamp(state.Position) - sample.Start : Math.Min(state.Position, state.Info.Duration - .04);
        string imagePath = Path.Combine(service.Cache, "still-" + Guid.NewGuid() + ".jpg");
        try
        {
            await Task.Delay(120, job.Token);
            await Engine.Run("ffmpeg.exe", "-v error -y -ss " + Engine.N(time) + " -i " + Engine.Q(path) + " -frames:v 1 -vf scale=1280:-2 -q:v 2 " + Engine.Q(imagePath), job.Token);
            if (job.IsCancellationRequested || video != state || playing) return;
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit(); image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; image.UriSource = new Uri(imagePath); image.EndInit(); image.Freeze();
            still.Source = image; stillSurface.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!job.IsCancellationRequested) Message("Кадр недоступен: " + ex.Message); }
        finally { if (File.Exists(imagePath)) File.Delete(imagePath); }
    }
    void FlushSeek()
    {
        if (!Double.IsNaN(pendingSeek) && opened)
        {
            player.Position = TimeSpan.FromSeconds(showingAfter && sample != null ? sample.Clamp(pendingSeek) - sample.Start : pendingSeek);
            lastSeek = DateTime.UtcNow; pendingSeek = Double.NaN;
        }
    }
    void Tick()
    {
        if (video == null || !opened) return;
        if (!Double.IsNaN(pendingSeek)) FlushSeek();
        if (playing && !timeline.Dragging && Double.IsNaN(pendingSeek))
        {
            double absolute = player.Position.TotalSeconds + (showingAfter && sample != null ? sample.Start : 0);
            if (showingAfter && sample != null && absolute >= sample.Start + sample.Duration - .025)
            {
                playing = false; player.Pause(); absolute = sample.Start + sample.Duration - .04; video.SetPosition(absolute); RequestStill(); UpdateTransport();
            }
            video.SetPosition(absolute);
            UpdateTimeline();
        }
    }
    void TogglePlay()
    {
        if (video == null || loading || !opened) return;
        if (playing) { player.Pause(); playing = false; video.SetPosition(player.Position.TotalSeconds + (showingAfter && sample != null ? sample.Start : 0)); RequestStill(); }
        else
        {
            if (showingAfter && sample != null && video.Position >= sample.Start + sample.Duration - .1)
            { video.Position = sample.Start; player.Position = TimeSpan.Zero; }
            else if (!showingAfter && video.Position >= video.Info.Duration - .1) { video.Position = 0; player.Position = TimeSpan.Zero; }
            stillSurface.Visibility = Visibility.Collapsed; if (stillJob != null) stillJob.Cancel(); player.Volume = 1; player.Play(); playing = true;
        }
        UpdateTransport();
        openingPlay = playing;
    }
    void Hotkey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.LeftShift || e.Key == Key.RightShift) { shiftHeld = true; return; }
        DependencyObject focused = Keyboard.FocusedElement as DependencyObject;
        while (focused != null)
        {
            if (focused is System.Windows.Controls.Primitives.TextBoxBase || focused is ComboBox || focused is ComboBoxItem || focused is Slider || focused is System.Windows.Controls.Primitives.ButtonBase) return;
            focused = focused is Visual ? VisualTreeHelper.GetParent(focused) : null;
        }
        if (busy || loading || video == null) return;
        double step = shiftHeld || (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 5 : 1;
        if (e.Key == Key.Space) TogglePlay();
        else if (e.Key == Key.Left) Seek(video.Position - step, true);
        else if (e.Key == Key.Right) Seek(video.Position + step, true);
        else if (e.Key == Key.Home) Seek(0, true);
        else if (e.Key == Key.End) Seek(video.Info.Duration, true);
        else return;
        e.Handled = true;
    }
    void UpdateTimeline()
    {
        if (video == null) return;
        timeline.Duration = video.Info.Duration; timeline.Start = video.Start; timeline.End = video.End; timeline.Position = video.Position;
        timeline.SampleStart = sample == null ? -1 : sample.Start; timeline.SampleEnd = sample == null ? -1 : sample.Start + sample.Duration; timeline.Refresh();
        positionText.Text = TimeText.Format(video.Position) + " / " + TimeText.Format(video.Info.Duration);
        selectionText.Text = "Выбрано: " + TimeText.Format(video.End - video.Start);
    }
    void UpdateTransport()
    {
        playButton.Content = playing ? "Ⅱ Пауза" : "▶ Воспроизвести";
        originalButton.Background = showingAfter ? AppTheme.Surface : AppTheme.Selected; originalButton.BorderBrush = showingAfter ? AppTheme.Border : AppTheme.Accent;
        afterButton.Background = showingAfter ? AppTheme.Selected : AppTheme.Surface; afterButton.BorderBrush = showingAfter ? AppTheme.Accent : AppTheme.Border;
        originalButton.FontWeight=showingAfter?FontWeights.Normal:FontWeights.Bold;afterButton.FontWeight=showingAfter?FontWeights.Bold:FontWeights.Normal;
        originalButton.BorderThickness=showingAfter?new Thickness(1):new Thickness(1,1,1,3);afterButton.BorderThickness=showingAfter?new Thickness(1,1,1,3):new Thickness(1);
    }
    void UpdateComparison()
    {
        bool current = false;
        try { current = valid && sample != null && sample.Current(video, PreviewKey()); } catch { }
        comparisonText.Text = (showingAfter ? "После сжатия" : "Оригинал") + " · " +
            (sample == null ? "Проба ещё не создана" : TimeText.Format(sample.Start) + "–" + TimeText.Format(sample.Start + sample.Duration) + " · " + sample.Description + " · " + (current ? "Актуальна" : "Настройки изменены. Обновите пробу"));
        if(listening>0)comparisonText.Text+=" · Прослушивание: только дорожка "+listening+" (экспорт: выбранная смесь)";
        afterButton.IsEnabled = current && !busy && !loading && listening==0 && !audioPending; UpdateTransport();
    }
    void UpdateControls()
    {
        if(exportButton==null)return;
        bool ready = video != null && valid && !busy && !loading && !audioPending;
        batchButton.IsEnabled=!busy&&!loading&&!audioPending;
        exportButton.IsEnabled = ready&&DestinationValid();previewButton.IsEnabled =ready&&listening==0; estimateButton.IsEnabled = ready;
        fastButton.IsEnabled=ready&&DestinationValid();chooseFolder.IsEnabled=outputName.IsEnabled=!busy&&!loading;
        limitField.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;limitBox.IsEnabled=!busy&&!loading;
        qualityField.Visibility=resolutionField.Visibility=mode.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
        cancelButton.Visibility = busy || loading ? Visibility.Visible : Visibility.Collapsed;
        openResultButton.Visibility = folderButton.Visibility = result == null ? Visibility.Collapsed : Visibility.Visible;
        settings.IsEnabled = true;
        // Cancel must remain operable while settings are locked for an operation.
        foreach (var c in new Control[] { mode, quality, resolution, fps, audio, bitrateBox, audioBitrate }) c.IsEnabled = !busy && !loading;
        quality.IsEnabled = resolution.IsEnabled = fps.IsEnabled = !busy && !loading && mode.SelectedIndex == 0;
        startBox.IsEnabled = endBox.IsEnabled = timeline.IsEnabled = !busy && !loading && video != null;
        playButton.IsEnabled = originalButton.IsEnabled = video != null && !loading;
        UpdateAudioPanel();RefreshSummary();UpdateComparison();
    }
    void SwitchSource(bool after, double absolute, bool resume)
    {
        string path = after && sample != null ? sample.After : reference;
        if (String.IsNullOrEmpty(path)) return;
        showingAfter = after;
        if (after) absolute = sample.Clamp(absolute);
        video.SetPosition(absolute);
        openingPosition = after ? absolute - sample.Start : absolute; openingPlay = resume;
        opened = false; pendingSeek = Double.NaN; player.Volume = resume ? 1 : 0; mediaGeneration++; mediaRetry = 0;
        player.Close(); player.Source = new Uri(path); player.Play();
        playing = resume; if (!resume) RequestStill(); else stillSurface.Visibility = Visibility.Collapsed; UpdateComparison(); UpdateTimeline();
    }
    void Compare(bool after)
    {
        if (video == null || loading) return;
        if (after && (sample == null || !sample.Current(video, PreviewKey()))) { Message("Настройки изменены. Обновите пробу."); return; }
        SwitchSource(after, video.Position, playing);
    }

    async void Choose()
    {
        if (busy) { Message("Дождитесь завершения или отмените обработку."); return; }
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect=true,Filter = L.T("Видео|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v;*.wmv;*.mpg;*.mpeg;*.mts;*.m2ts;*.ts;*.ogv;*.flv;*.3gp|Все файлы|*.*") };
        if (dialog.ShowDialog(this) == true) await OpenInputs(dialog.FileNames);
    }
    public async Task LoadVideo(string path)
    {
        if (busy) return;
        if (sourceJob != null) sourceJob.Cancel(); if (thumbnailJob != null) thumbnailJob.Cancel(); if (stillJob != null) stillJob.Cancel();
                if(levelJob!=null)levelJob.Cancel();if(peakJob!=null)peakJob.Cancel();
        if(levelJob!=null)levelJob.Cancel();if(peakJob!=null)peakJob.Cancel();audioPending=false;listening=0;
        var job = new CancellationTokenSource(); sourceJob = job;
        loading = true; valid = false; mediaGeneration++; player.Close(); opened = false; showingAfter = false; video = null; sample = null; result = null; reference = null;
        still.Source = null; stillSurface.Visibility = Visibility.Collapsed;
        propertyText.Text = ""; estimate.Text = ""; positionText.Text = "00:00.000 / 00:00.000"; selectionText.Text = "";resultSummary.Visibility=Visibility.Collapsed;
        sync = true; startBox.Clear(); endBox.Clear(); sync = false; startError.Text = endError.Text = "";
        timeline.Duration = 0; timeline.Frames = new System.Collections.Generic.List<ImageSource>(); timeline.Refresh();
        Message("Анализ видео…"); fileName.Text = Path.GetFileName(path); progress.IsIndeterminate = true; UpdateControls();
        try
        {
            var info = await Engine.Probe(path, job.Token);
            if (sourceJob != job) return;
            var state = new VideoState { Source = path, Info = info, End = info.Duration };
            video = state;
            sync = true; audio.Items.Clear();
            gainFirst.Value=gainSecond.Value=100;referenceGain=referenceMixGain=1;referenceListening=0;peakText.Text="Уровень фрагмента ещё не проверен";
            for (int a = 0; a < info.Audio.Count; a++)
                audio.Items.Add(new AudioChoice { Primary = info.Audio[a], Label = info.Names[a] });
            for (int a = 0; a < info.Audio.Count; a++)
                for (int b = a + 1; b < info.Audio.Count; b++)
                    audio.Items.Add(new AudioChoice { Primary = info.Audio[a], Secondary = info.Audio[b], Label = "Объединить дорожки " + (a + 1) + " + " + (b + 1) });
            if (info.Audio.Count == 0) audio.Items.Add(new AudioChoice { Primary = -1, Label = "Без звука" }); audio.SelectedIndex = 0; sync = false;
            propertyText.Text = info.Width + "×" + info.Height + " · " + info.Fps.ToString("0.###") + " кадров/с\n" + TimeText.Format(info.Duration) + " · " + (info.Size / 1000000.0).ToString("0.0") + " МБ\nПоворот: " + info.Rotation + "°\n" + String.Join("\n", info.Names) + (info.Rotation != 0 ? "\nДля просмотра создана совместимая копия с учётом поворота. Экспорт читает исходный файл." : "");
            SyncFields();
            thumbnailJob = new CancellationTokenSource(); thumbnailTask = LoadThumbnails(state, thumbnailJob.Token);
            Message(info.Audio.Count > 1 ? "Подготовка выбранной звуковой дорожки…" : "Подготовка проигрывателя…");
            reference = await PrepareReference(path, info, job.Token);
            referenceAudioIndex = audio.SelectedIndex;
            if (sourceJob != job) return;
            outputName.Text=UniqueName(Path.GetFileNameWithoutExtension(path)+(L.English?"_compressed.mp4":"_сжато.mp4"));
            loading = false; Validate(); SwitchSource(false, 0, false);
            Message("Готово. Выберите отрезок, параметры и имя результата.");
        }
        catch (OperationCanceledException) { if (sourceJob == job) Message("Загрузка отменена."); }
        catch (Exception ex) { if (sourceJob == job) Message("Ошибка: " + ex.Message); }
        finally { if (sourceJob == job) { loading = false; progress.IsIndeterminate = false; UpdateControls(); } }
    }
    async Task LoadThumbnails(VideoState state, CancellationToken ct)
    {
        try
        {
            var images = await service.Thumbnails(state.Source, state.Info, ct);
            if (!ct.IsCancellationRequested && video == state) { timeline.Frames = images; timeline.Refresh(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (video == state) timeline.ToolTip = "Миниатюры недоступны: " + ex.Message; }
    }
    async Task ChangeAudio(bool settingsChange=true)
    {
        if (busy || loading) return;
        if(peakJob!=null)peakJob.Cancel();peakText.Text="Проверьте уровень с выбранными настройками";peakText.Foreground=AppTheme.Muted;
        if(settingsChange)InvalidateSample();
        var state = video; double pos = state.Position; bool resume = playing;
        var job = new CancellationTokenSource(); if (sourceJob != null) sourceJob.Cancel(); sourceJob = job;
        loading = true; mediaGeneration++; player.Close(); opened = false; playing = false; openingPlay = false; player.Volume = 0; UpdateControls(); Message("Подготовка выбранной звуковой дорожки…");
        try
        {
            string path = await PrepareReference(state.Source, state.Info, job.Token);
            if (video != state || sourceJob != job) return;
            reference = path; referenceAudioIndex = audio.SelectedIndex;referenceGain=Gain;referenceMixGain=MixGain;referenceListening=listening; loading = false; SwitchSource(false, pos, resume); Message(listening>0?"Прослушивание только дорожки "+listening+". Экспорт использует выбранную смесь.":SelectedMixAudio >= 0 ? "Две дорожки объединены. Громкость применяется в пробе и экспорте." : "Выбранная дорожка и громкость применяются в пробе и экспорте.");
        }
        catch (OperationCanceledException)
        {
            if (sourceJob == job && video == state)
            {
                sync = true; audio.SelectedIndex = referenceAudioIndex;gainFirst.Value=referenceGain*100;gainSecond.Value=referenceMixGain*100;listening=referenceListening;sync = false;
                loading = false; SwitchSource(false, pos, false); Message("Подготовка звука отменена. Сохранена предыдущая дорожка.");
            }
        }
        catch (Exception ex)
        {
            if (sourceJob == job && video == state)
            {
                sync = true; audio.SelectedIndex = referenceAudioIndex;gainFirst.Value=referenceGain*100;gainSecond.Value=referenceMixGain*100;listening=referenceListening;sync = false;
                loading = false; SwitchSource(false, pos, false); Message("Ошибка подготовки звука: " + ex.Message + " Сохранена предыдущая дорожка.");
            }
        }
        finally { if (sourceJob == job) { loading = false; UpdateControls(); } }
    }
    async void Work(Func<CancellationToken, Task> action)
    {
        if (busy || loading) return;
        busy = true; operation = new CancellationTokenSource(); player.Pause(); playing = false; openingPlay = false; UpdateControls();
        try { await action(operation.Token); }
        catch (OperationCanceledException) { Message("Обработка отменена. Можно запустить снова."); }
        catch (Exception ex) { Message("Ошибка: " + ex.Message); }
        finally { busy = false; operation.Dispose(); operation = null; progress.IsIndeterminate = false; UpdateControls(); }
    }
    void Progress(string stage, double value)
    {
        Dispatcher.Invoke(() => { status.Text = stage + (stage.Contains("Проверка") ? "…" : " · " + (value * 100).ToString("0") + "%"); progress.IsIndeterminate = stage.Contains("Проверка"); progress.Value = value * 100; });
    }
    void CreatePreview()
    {
        if (!valid || reference == null) return;
        var state = video; var p = Plan(); string key = PreviewKey(); int revision = video.Revision; int track = SelectedAudio, mix = SelectedMixAudio;
        double duration = Math.Min(4, p.Duration), start = Math.Max(state.Start, Math.Min(state.Position, state.End - duration));
        string target = Path.Combine(service.Cache, "sample-" + PreviewService.Hash(key + "|" + Engine.N(start)) + ".mp4");
        Work(async ct =>
        {
            Message("Подготовка пробы…");
            if (!File.Exists(target)) await Engine.Encode(state.Source, target, state.Info, p, start, duration, track, ct, Progress, mix,Gain,MixGain);
            var sampleInfo = await Engine.Probe(target, ct);
            // Some Windows playback filters reject video-only MP4. A view-only
            // remux copies the encoded video and adds digital silence; export stays video-only.
            string playable = sampleInfo.Audio.Count == 0 ? await service.Reference(target, sampleInfo, -1, ct) : target;
            if (video != state || revision != state.Revision) return;
            sample = new PreviewState { After = playable, Original = reference, Key = key, Revision = revision, Start = start, Duration = duration, Description = p.Height + "p / " + p.Fps.ToString("0.###") + " FPS / " + (p.Strict || p.Video > 0 ? p.Video + " кбит/с" : "CRF " + p.Crf) + " / " + audio.Text+" · "+gainFirst.Value.ToString("0")+"%"+(mix>=0?" / "+gainSecond.Value.ToString("0")+"%":"") };
            SwitchSource(true, sample.Clamp(state.Position), false); UpdateTimeline(); Message("Проба готова. Сравнивайте оригинал и результат.");
        });
    }
    void EstimateSize()
    {
        if (!valid) return;
        var p = Plan(); if (p.Strict || p.Video > 0) { Validate(); return; }
        int track = SelectedAudio, mix = SelectedMixAudio; var state = video;
        string estimateKey=PreviewKey();
        Work(async ct =>
        {
            long sum = 0; double duration = Math.Min(2, p.Duration);
            for (int k = 0; k < 3; k++)
            {
                string target = Path.Combine(service.Cache, "estimate-" + Guid.NewGuid() + ".mp4");
                try { await Engine.Encode(state.Source, target, state.Info, p, state.Start + (p.Duration - duration) * k / 2, duration, track, ct, Progress, mix,Gain,MixGain); sum += new FileInfo(target).Length; }
                finally { if (File.Exists(target)) File.Delete(target); }
            }
            double mb = sum / 3.0 / duration * p.Duration / 1000000;
            measuredEstimate=(mb*.75).ToString("0.0")+"–"+(mb*1.35).ToString("0.0")+" МБ, оценка";measuredKey=estimateKey;
            estimate.Text = "По трём пробам: " + measuredEstimate;RefreshSummary();Message("Оценка готова.");
        });
    }
    void Export()
    {
        if (!valid || audioPending || !DestinationValid()) return;
        var p = Plan(); var state = video; int track = SelectedAudio, mix = SelectedMixAudio;
        string target=DestinationPath;SaveSettings();
        Work(async ct =>
        {
            var watch = Stopwatch.StartNew();
            await Engine.Encode(state.Source, target, state.Info, p, state.Start, p.Duration, track, ct, Progress, mix,Gain,MixGain);
            var saved=await Engine.Probe(target,CancellationToken.None);CompleteResult(target,state.Info,saved.Duration,watch,"Сжатие завершено");
        });
    }
    void CopyOriginal()
    {
        if (video == null || busy || loading || audioPending || !DestinationValid()) return;
        var state=video;long limit=mode.SelectedIndex==1?LimitBytes:0;
        string target=Path.Combine(preferences.Folder,UniqueName(Path.GetFileNameWithoutExtension(outputName.Text)+(L.English?"_lossless":"_без_сжатия")+Path.GetExtension(state.Source)));
        Work(async ct =>
        {
            Message("Поиск ключевых кадров…");progress.IsIndeterminate=true;
            var range=await Engine.SnapCut(state.Source,state.Info,state.Start,state.End,ct);
            ct.ThrowIfCancellationRequested();if(!ConfirmCut(range,target)){Message("Быстрая обрезка отменена.");return;}
            var watch=Stopwatch.StartNew();Message("Сохранение без перекодирования…");
            await Engine.FastCut(state.Source,target,state.Info,range,ct,limit);
            var saved=await Engine.Probe(target,CancellationToken.None);CompleteResult(target,state.Info,saved.Duration,watch,"Обрезка без сжатия завершена");
        });
    }
    void SaveSettings()
    {
        preferences.Mode = mode.SelectedIndex; preferences.Quality = quality.SelectedIndex; preferences.Resolution = resolution.SelectedIndex; preferences.Fps = fps.SelectedIndex;
        int br; if (Int32.TryParse(bitrateBox.Text, out br) && br >= 0 && br <= 200000) preferences.Bitrate = br;
        preferences.Muted = player.IsMuted;
        preferences.Language=L.English?"en":"ru";
        preferences.AudioBitrate=SelectedAudioBitrate;
        try{preferences.LimitMB=LimitBytes/1000000.0;}catch{}
        try { preferences.Save(); } catch (Exception ex) { Message("Не удалось сохранить настройки: " + ex.Message); }
    }
}








