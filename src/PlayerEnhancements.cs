using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

partial class PlayerWindow
{
    readonly TextBox limitBox=new TextBox(), outputName=new TextBox();
    readonly TextBlock limitError=Error(), destinationError=Error(), summary=Text("Откройте видео"), destination=Text("",11), resultSummary=Text("",12), peakText=Text("Уровень фрагмента ещё не проверен",12);
    readonly Slider gainFirst=new Slider{Minimum=0,Maximum=200,Value=100,TickFrequency=1,IsSnapToTickEnabled=true,SmallChange=5,LargeChange=10}, gainSecond=new Slider{Minimum=0,Maximum=200,Value=100,TickFrequency=1,IsSnapToTickEnabled=true,SmallChange=5,LargeChange=10};
    readonly TextBlock firstLevel=Text("100%"),secondLevel=Text("100%"),firstName=Text("Первая дорожка",12),secondName=Text("Вторая дорожка",12);
    readonly StackPanel soundPage=new StackPanel();
    readonly ContentControl optionsPage=new ContentControl();
    readonly ComboBox audioBitrate=new ComboBox();
    static readonly int[] AudioRates={64,96,128,192,256,320};
    int SelectedAudioBitrate {get{return AudioRates[Math.Max(0,audioBitrate.SelectedIndex)];}}
    Button videoTab,soundTab,listenFirst,listenSecond,listenAll,peakButton,fastButton,chooseFolder;
    FrameworkElement limitField,secondGainRow,qualityField,resolutionField;
    CancellationTokenSource levelJob,peakJob;
    bool audioPending;
    string measuredEstimate,measuredKey;
    int listening,referenceListening;
    double referenceGain=1,referenceMixGain=1;
    double Gain {get{return gainFirst.Value/100;}}
    double MixGain {get{return gainSecond.Value/100;}}
    void UpdateMuteIcon()
    {
        var icon=new Grid{Width=24,Height=24,IsHitTestVisible=false};
        icon.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M2,9 L6,9 L11,5 L11,19 L6,15 L2,15 Z"),Stroke=AppTheme.Ink,StrokeThickness=1.8,StrokeLineJoin=PenLineJoin.Round});
        icon.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(player.IsMuted?"M3,3 L21,21":"M15,8 C18,10 18,14 15,16 M18,5 C24,9 24,15 18,19"),Stroke=player.IsMuted?AppTheme.Accent:AppTheme.Ink,StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
        muteButton.Content=icon;
        string action=player.IsMuted?"Включить звук":"Выключить звук";
        muteButton.ToolTip=action+" в предпросмотре";
        AutomationProperties.SetName(muteButton,action);
        AutomationProperties.SetItemStatus(muteButton,player.IsMuted?"Звук выключен":"Звук включён");
        AutomationProperties.SetHelpText(muteButton,"Переключает только звук предпросмотра. Звук сохранённого видео не меняется.");
    }
    long LimitBytes
    {
        get
        {
            double value;
            if(!Double.TryParse(limitBox.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out value)||!TimeText.Finite(value)||value<.1||value>10000)
                throw new Exception("Введите лимит от 0,1 до 10000 МБ.");
            return (long)Math.Floor(value*1000000);
        }
    }
    string DestinationPath {get{return Path.Combine(preferences.Folder,outputName.Text.Trim());}}
    void BuildSettings(Border card)
    {
        var oldScroll=card.Child as ScrollViewer;if(oldScroll!=null)oldScroll.Content=null;
        card.Child=null; card.Padding=new Thickness(15);
        var dock=new DockPanel();card.Child=dock;
        var navigation=new UniformGrid{Columns=2,Margin=new Thickness(0,0,0,8)};
        videoTab=Button("Видео","VideoPage",()=>ShowPage(false));soundTab=Button("Звук","SoundPage",()=>ShowPage(true));
        navigation.Children.Add(videoTab);navigation.Children.Add(soundTab);DockPanel.SetDock(navigation,Dock.Top);dock.Children.Add(navigation);
        AddCombo(settings,"Режим",mode,"CompressionMode",new[]{"По качеству","Лимит размера"},preferences.Mode);
        limitBox.Text=preferences.LimitMB.ToString("0.###",CultureInfo.InvariantCulture);
        limitField=Field("Лимит, МБ · 1 МБ = 1 000 000 байт",limitBox,limitError,"SizeLimit");settings.Children.Add(limitField);
        limitBox.TextChanged+=(s,e)=>{if(!sync)SettingsChanged();};
        var qualityPanel=new StackPanel();AddCombo(qualityPanel,"Качество",quality,"Quality",new[]{"Высокое","Среднее","Компактное"},preferences.Quality);qualityField=qualityPanel;settings.Children.Add(qualityPanel);
        var resolutionPanel=new StackPanel();AddCombo(resolutionPanel,"Разрешение",resolution,"Resolution",new[]{"Оригинал","1440p","1080p","720p","480p","360p","240p"},preferences.Resolution);resolutionField=resolutionPanel;settings.Children.Add(resolutionPanel);
        estimate.FontSize=12;estimate.Foreground=AppTheme.Muted;estimate.Margin=new Thickness(0,10,0,6);settings.Children.Add(estimate);
        previewButton=Button("Обновить пробу · 4 с","CreatePreview",CreatePreview);settings.Children.Add(previewButton);
        estimateButton=Button("Оценить размер","EstimateSize",EstimateSize);settings.Children.Add(estimateButton);
        var advanced=new StackPanel();
        AddCombo(advanced,"Частота кадров",fps,"FrameRate",new[]{"Исходная","60","30","24"},preferences.Fps);
        bitrateBox.Text=preferences.Bitrate.ToString();advanced.Children.Add(Field("Битрейт, кбит/с · 0 = качество",bitrateBox,bitrateError,"Bitrate"));
        advanced.Children.Add(Button("Открыть журнал","OpenLog",()=>Process.Start("notepad.exe",Engine.Q(Engine.Log))));
        settings.Children.Add(new Expander{Header="Дополнительно",Content=advanced,Margin=new Thickness(0,12,0,0)});
        propertyText.Foreground=AppTheme.Muted;settings.Children.Add(new Expander{Header="Свойства файла",Content=propertyText});

        AddCombo(soundPage,"Сжатие звука · AAC",audioBitrate,"AudioBitrate",Array.ConvertAll(AudioRates,x=>x+" кбит/с"),Array.IndexOf(AudioRates,preferences.AudioBitrate));
        var bitrateNote=Text("Меньше битрейт — меньше размер. В режиме лимита размер делится между видео и звуком.",11);bitrateNote.Foreground=AppTheme.Muted;soundPage.Children.Add(bitrateNote);
        audioBitrate.SelectionChanged+=(s,e)=>{if(!sync){SettingsChanged();SaveSettings();}};
        var soundTitle=Text("Звуковые дорожки",18);soundTitle.Margin=new Thickness(0,12,0,0);soundTitle.FontWeight=FontWeights.SemiBold;soundPage.Children.Add(soundTitle);
        Id(audio,"AudioTrack");AutomationProperties.SetName(audio,"Звуковые дорожки");audio.Margin=new Thickness(0,12,0,14);soundPage.Children.Add(audio);
        soundPage.Children.Add(GainRow(firstName,gainFirst,firstLevel,"VolumeFirst"));
        secondGainRow=GainRow(secondName,gainSecond,secondLevel,"VolumeSecond");soundPage.Children.Add(secondGainRow);
        var audition=new UniformGrid{Columns=3,Margin=new Thickness(0,8,0,6)};
        listenAll=Button("Смесь","ListenMix",()=>Listen(0));listenFirst=Button("Только 1","ListenFirst",()=>Listen(1));listenSecond=Button("Только 2","ListenSecond",()=>Listen(2));
        audition.Children.Add(listenAll);audition.Children.Add(listenFirst);audition.Children.Add(listenSecond);soundPage.Children.Add(audition);
        var note=Text("Прослушивание не меняет экспорт. 100% в смеси = половина исходного уровня дорожки.",11);note.Foreground=AppTheme.Muted;soundPage.Children.Add(note);
        peakText.Margin=new Thickness(0,8,0,4);soundPage.Children.Add(peakText);
        peakButton=Button("Проверить уровень · 4 с","CheckPeak",CheckPeak);soundPage.Children.Add(peakButton);
        peakButton.ToolTip="Измеряется пик фрагмента до ограничителя. При сжатии ограничитель защищает от перегрузки.";
        gainFirst.ValueChanged+=(s,e)=>LevelsChanged();gainSecond.ValueChanged+=(s,e)=>LevelsChanged();

        var actions=new StackPanel{Margin=new Thickness(0,10,0,0)};
        summary.FontWeight=FontWeights.SemiBold;summary.Margin=new Thickness(3,0,3,6);Id(summary,"ExportSummary");actions.Children.Add(summary);
        var folderRow=new DockPanel();chooseFolder=Button("Папка…","ChooseFolder",ChooseDestination);DockPanel.SetDock(chooseFolder,Dock.Right);folderRow.Children.Add(chooseFolder);
        destination.TextTrimming=TextTrimming.CharacterEllipsis;destination.TextWrapping=TextWrapping.NoWrap;destination.VerticalAlignment=VerticalAlignment.Center;folderRow.Children.Add(destination);actions.Children.Add(folderRow);
        outputName.Text=L.English?"video_compressed.mp4":"video_сжато.mp4";actions.Children.Add(Field("Имя результата",outputName,destinationError,"OutputName"));
        outputName.TextChanged+=(s,e)=>UpdateControls();
        exportButton=Button("Сжать и сохранить","Export",Export);exportButton.Background=AppTheme.Accent;exportButton.Foreground=AppTheme.Background;exportButton.BorderBrush=AppTheme.Accent;exportButton.FontWeight=FontWeights.Bold;exportButton.Height=44;actions.Children.Add(exportButton);
        fastButton=Button("Обрезать без сжатия…","FastCut",CopyOriginal);actions.Children.Add(fastButton);
        cancelButton=Button("Отменить обработку","Cancel",()=>{if(operation!=null)operation.Cancel();if(sourceJob!=null)sourceJob.Cancel();});actions.Children.Add(cancelButton);
        var results=new UniformGrid{Columns=2};openResultButton=Button("Открыть файл","OpenResult",()=>{if(result!=null)Process.Start(result);});folderButton=Button("Папка файла","ShowFolder",()=>{if(result!=null)Process.Start("explorer.exe","/select,"+Engine.Q(result));});results.Children.Add(openResultButton);results.Children.Add(folderButton);actions.Children.Add(results);
        DockPanel.SetDock(actions,Dock.Bottom);dock.Children.Add(actions);
        dock.Children.Add(new ScrollViewer{Content=optionsPage,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        resultSummary.Visibility=Visibility.Collapsed;resultSummary.Margin=new Thickness(0,0,0,5);ShowPage(false);
    }
    FrameworkElement GainRow(TextBlock name,Slider slider,TextBlock value,string id)
    {
        var panel=new StackPanel{Margin=new Thickness(0,4,0,2)};panel.Children.Add(name);
        var row=new DockPanel();value.Width=48;value.TextAlignment=TextAlignment.Right;value.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(value,Dock.Right);row.Children.Add(value);slider.MinHeight=32;Id(slider,id);AutomationProperties.SetName(slider,id=="VolumeFirst"?"Громкость первой дорожки, %":"Громкость второй дорожки, %");row.Children.Add(slider);panel.Children.Add(row);return panel;
    }
    void ShowPage(bool sound)
    {
        optionsPage.Content=sound?(object)soundPage:settings;
        L.Localize(soundPage);L.Localize(settings);
        Dispatcher.BeginInvoke(new Action(()=>L.Localize(optionsPage)),System.Windows.Threading.DispatcherPriority.Loaded);
        foreach(var b in new[]{videoTab,soundTab}){b.Background=AppTheme.Surface;b.BorderThickness=new Thickness(1);b.FontWeight=FontWeights.Normal;}
        var selected=sound?soundTab:videoTab;selected.Background=AppTheme.Selected;selected.BorderThickness=new Thickness(1,1,1,3);selected.BorderBrush=AppTheme.Accent;selected.FontWeight=FontWeights.Bold;
        var other=sound?videoTab:soundTab;other.BorderBrush=AppTheme.Border;
    }
    void UpdateAudioPanel()
    {
        if(listenAll==null)return;
        bool available=video!=null&&SelectedAudio>=0, pair=SelectedMixAudio>=0, ready=!busy&&!loading;
        firstLevel.Text=gainFirst.Value.ToString("0")+"%";secondLevel.Text=gainSecond.Value.ToString("0")+"%";
        firstName.Text=available?video.Info.Names[video.Info.Audio.IndexOf(SelectedAudio)]:"Нет звуковой дорожки";
        secondName.Text=pair?video.Info.Names[video.Info.Audio.IndexOf(SelectedMixAudio)]:"Вторая дорожка";
        secondGainRow.Visibility=pair?Visibility.Visible:Visibility.Collapsed;
        gainFirst.IsEnabled=available&&ready;gainSecond.IsEnabled=pair&&ready;
        listenFirst.IsEnabled=listenAll.IsEnabled=available&&ready&&!audioPending;listenSecond.IsEnabled=pair&&ready&&!audioPending;peakButton.IsEnabled=available&&ready&&!audioPending&&peakJob==null;
        foreach(var b in new[]{listenAll,listenFirst,listenSecond}){b.BorderThickness=new Thickness(1);b.FontWeight=FontWeights.Normal;b.Background=AppTheme.Surface;}
        var active=listening==1?listenFirst:listening==2?listenSecond:listenAll;active.BorderThickness=new Thickness(1,1,1,3);active.FontWeight=FontWeights.Bold;active.Background=AppTheme.Selected;
    }
    async void Listen(int value){if(busy||loading||video==null)return;listening=value;await ChangeAudio(false);}
    Task<string> PrepareReference(string path,Video info,CancellationToken ct)
    {
        return listening==2?service.Reference(path,info,SelectedMixAudio,ct,-1,MixGain):service.Reference(path,info,SelectedAudio,ct,listening==1?-1:SelectedMixAudio,Gain,MixGain);
    }
    async void LevelsChanged()
    {
        UpdateAudioPanel();if(sync||video==null)return;
        if(levelJob!=null)levelJob.Cancel();if(peakJob!=null)peakJob.Cancel();
        var job=new CancellationTokenSource();levelJob=job;audioPending=true;peakText.Text="Громкость изменена. Проверьте уровень фрагмента.";InvalidateSample();UpdateControls();
        try{await Task.Delay(500,job.Token);if(!job.IsCancellationRequested)await ChangeAudio();}
        catch(OperationCanceledException){}
        finally{if(levelJob==job){audioPending=false;levelJob=null;UpdateControls();}}
    }
    async void CheckPeak()
    {
        if(video==null||SelectedAudio<0||loading||busy)return;
        if(peakJob!=null)peakJob.Cancel();var job=new CancellationTokenSource();peakJob=job;var state=video;
        double duration=Math.Min(4,state.End-state.Start),start=Math.Max(state.Start,Math.Min(state.Position,state.End-duration));int revision=state.Revision;
        peakText.Text="Измерение уровня…";UpdateAudioPanel();
        try
        {
            double peak=await Engine.Peak(state.Source,state.Info,start,duration,SelectedAudio,SelectedMixAudio,job.Token,Gain,MixGain);
            if(video!=state||state.Revision!=revision||job.IsCancellationRequested)return;
            peakText.Text=TimeText.Format(start)+"–"+TimeText.Format(start+duration)+" · "+(Double.IsNegativeInfinity(peak)?"тишина":peak.ToString("0.0")+" dBFS")+(peak>=0?" · Перегрузка до ограничителя":peak> -1?" · Близко к перегрузке":" · Запас уровня есть");
            peakText.Foreground=peak>=-1?AppTheme.Accent:AppTheme.Ink;
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(video==state)peakText.Text="Уровень не измерен: "+ex.Message;}
        finally{if(peakJob==job){peakJob=null;UpdateAudioPanel();}}
    }
    bool DestinationValid()
    {
        string name=outputName.Text.Trim();
        if(name.Length==0||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name=="."||name==".."||name.EndsWith(".")||name.EndsWith(" ")){destinationError.Text="Введите допустимое имя файла MP4.";return false;}
        if(!name.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)){destinationError.Text="Имя должно заканчиваться на .mp4.";return false;}
        if(!Directory.Exists(preferences.Folder)){destinationError.Text="Выберите существующую папку.";return false;}
        if(File.Exists(DestinationPath)){destinationError.Text="Файл уже существует. Измените имя.";return false;}
        destinationError.Text="";return true;
    }
    sealed class FolderOwner:System.Windows.Forms.IWin32Window
    { public IntPtr Handle{get;private set;} public FolderOwner(IntPtr handle){Handle=handle;} }
    void ChooseDestination()
    {
        using(var dialog=new System.Windows.Forms.FolderBrowserDialog{SelectedPath=preferences.Folder,Description=L.T("Папка для сохранения видео")})
            if(dialog.ShowDialog(new FolderOwner(new WindowInteropHelper(this).Handle))==System.Windows.Forms.DialogResult.OK){preferences.Folder=dialog.SelectedPath;SaveSettings();UpdateControls();}
    }
    void RefreshSummary()
    {
        if(exportButton==null)return;
        destination.Text="Папка: "+preferences.Folder;destination.ToolTip=preferences.Folder;
        if(video==null){summary.Text="Откройте видео";return;}
        try
        {
            var p=Plan();summary.Text=TimeText.Format(p.Duration)+" → "+p.Height+"p · "+p.Fps.ToString("0.##")+" FPS\n"+(p.Strict?"Меньше "+(p.LimitBytes/1000000.0).ToString("0.###")+" МБ":"Размер: "+(p.Video>0?((p.Video+p.Audio)*p.Duration/8000).ToString("0.0")+" МБ, оценка":measuredKey==PreviewKey()?measuredEstimate:"оцените по пробам"));
        }
        catch{summary.Text="Исправьте параметры перед сохранением";}
    }
    string UniqueName(string name)
    {
        string stem=Path.GetFileNameWithoutExtension(name),ext=Path.GetExtension(name);int n=2;
        while(File.Exists(Path.Combine(preferences.Folder,name)))name=stem+"_"+(n++)+ext;
        return name;
    }
    void CompleteResult(string path,Video state,double duration,Stopwatch watch,string operationName)
    {
        result=path;long bytes=new FileInfo(path).Length;
        resultSummary.Text="Последний результат · Исходник (весь): "+(state.Size/1000000.0).ToString("0.00")+" МБ → Файл: "+(bytes/1000000.0).ToString("0.00")+" МБ · "+TimeText.Format(duration)+" · Обработка "+TimeText.Format(watch.Elapsed.TotalSeconds);
        if(Math.Abs(duration-state.Duration)<.1){double percent=100.0*(1-bytes/(double)state.Size);resultSummary.Text+=" · "+Math.Abs(percent).ToString("0.0")+"% "+(percent>=0?"меньше":"больше");}
        resultSummary.Visibility=Visibility.Visible;Message(operationName+". Результат проверен и сохранён.");progress.Value=100;
        outputName.Text=UniqueName(outputName.Text);
    }
    bool ConfirmCut(CutRange range,string target)
    {
        var dialog=new Window{Title="Обрезка без сжатия",Owner=this,Width=530,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,Background=AppTheme.Background,Foreground=AppTheme.Ink,Resources=Resources,FontFamily=FontFamily};AppTheme.DarkTitle(dialog);
        var panel=new StackPanel{Margin=new Thickness(22)};dialog.Content=panel;
        panel.Children.Add(Text("Границы по ключевым кадрам",19));panel.Children.Add(Text(TimeText.Format(range.Start)+"–"+TimeText.Format(range.End)+" · "+TimeText.Format(range.Duration)));
        panel.Children.Add(Text("Границы расширены до ключевых кадров. Видео и все исходные звуковые дорожки сохраняются без перекодирования. Громкость, смешивание и выбранное разрешение здесь не применяются.",13));
        panel.Children.Add(Text(target,12));
        var buttons=new WrapPanel{Margin=new Thickness(0,16,0,0)};var save=Button("Сохранить фрагмент","ConfirmFastCut",()=>dialog.DialogResult=true);var cancel=Button("Отмена","CancelFastCut",()=>dialog.DialogResult=false);cancel.IsCancel=true;buttons.Children.Add(save);buttons.Children.Add(cancel);panel.Children.Add(buttons);
        return dialog.ShowDialog()==true;
    }
}
