using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;

class BatchWindow:Window
{
    readonly ObservableCollection<BatchItem> items=new ObservableCollection<BatchItem>();
    readonly TextBox limit=new TextBox(),folder=new TextBox();
    readonly ComboBox audio=new ComboBox();
    readonly ComboBox audioBitrate=new ComboBox();
    static readonly int[] AudioRates={64,96,128,192,256,320};
    readonly CheckBox recursive=new CheckBox{Content="Включая вложенные папки",IsChecked=true,Foreground=AppTheme.Ink,Margin=new Thickness(5,8,5,8)};
    readonly TextBlock status=Label("Добавьте папку или несколько видео"),count=Label("Очередь пуста"),issues=Label("");
    readonly ProgressBar progress=new ProgressBar{Height=6,Maximum=100,Margin=new Thickness(0,7,0,0)};
    readonly DataGrid grid=new DataGrid();
    Button filesButton,folderButton,removeButton,clearButton,startButton,cancelButton,destinationButton;
    CancellationTokenSource runJob,scanJob;
    bool addingRows;
    public bool Running {get{return runJob!=null||scanJob!=null;}}
    static TextBlock Label(string text){return new TextBlock{Text=text,Foreground=AppTheme.Ink,TextWrapping=TextWrapping.Wrap};}
    static void Id(DependencyObject element,string id,string name=null){AutomationProperties.SetAutomationId(element,id);if(name!=null)AutomationProperties.SetName(element,name);}
    Button Button(string text,string id,Action action)
    {
        var b=new Button{Content=text,Margin=new Thickness(0,0,8,0),Padding=new Thickness(12,8,12,8)};Id(b,id);
        b.Click+=(s,e)=>{try{action();}catch(Exception ex){status.Text="Ошибка: "+ex.Message;}};return b;
    }
    public BatchWindow(Window owner,IEnumerable<string> initial,long limitBytes,string outputFolder,int audioRate=96)
    {
        Owner=owner;Title="Сжатие папки и файлов";Width=1120;Height=780;MinWidth=850;MinHeight=650;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=AppTheme.Background;Foreground=AppTheme.Ink;FontFamily=owner.FontFamily;FontSize=13;Resources=owner.Resources;AppTheme.DarkTitle(this);
        var root=new DockPanel{Margin=new Thickness(22)};Content=root;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        var heading=new DockPanel();var language=L.LanguageBox();DockPanel.SetDock(language,Dock.Right);heading.Children.Add(language);var title=Label("Сжать папку / несколько видео");title.FontSize=22;title.FontWeight=FontWeights.Bold;title.Foreground=AppTheme.Accent;heading.Children.Add(title);top.Children.Add(heading);
        var hint=Label("Каждое видео целиком, отдельно до указанного размера. Файлы обрабатываются по очереди; обрезка и громкость из основного окна не применяются.");hint.Foreground=AppTheme.Muted;hint.Margin=new Thickness(0,6,0,14);top.Children.Add(hint);
        var settings=new Grid();settings.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(170)});settings.ColumnDefinitions.Add(new ColumnDefinition());settings.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(230)});
        limit.Text=(limitBytes/1000000.0).ToString("0.###",CultureInfo.InvariantCulture);Id(limit,"BatchLimit","Лимит на каждый файл, МБ");
        folder.Text=outputFolder;Id(folder,"BatchDestination","Папка результатов");
        audio.Items.Add("Все исходные дорожки");audio.Items.Add("Смешать первые две");audio.Items.Add("Первая дорожка");audio.Items.Add("Без звука");audio.SelectedIndex=0;Id(audio,"BatchAudio","Звук в очереди");
        var sizeField=Field("Лимит на файл, МБ",limit);sizeField.Margin=new Thickness(0,0,14,0);settings.Children.Add(sizeField);
        var destination=new DockPanel();destinationButton=Button("Папка…","BatchChooseDestination",ChooseDestination);destinationButton.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(destinationButton,Dock.Right);destination.Children.Add(destinationButton);destination.Children.Add(folder);
        var destinationField=Field("Папка результатов",destination);destinationField.Margin=new Thickness(0,0,14,0);Grid.SetColumn(destinationField,1);settings.Children.Add(destinationField);
        var audioField=new StackPanel();audioField.Children.Add(Field("Звук",audio));
        foreach(int rate in AudioRates)audioBitrate.Items.Add(rate+" кбит/с");audioBitrate.SelectedIndex=Array.IndexOf(AudioRates,audioRate);Id(audioBitrate,"BatchAudioBitrate","Сжатие звука · AAC");
        audioField.Children.Add(Field("Сжатие звука · AAC",audioBitrate));Grid.SetColumn(audioField,2);settings.Children.Add(audioField);top.Children.Add(settings);
        var sources=new WrapPanel{Margin=new Thickness(0,14,0,10)};
        filesButton=Button("Добавить видео…","BatchAddFiles",ChooseFiles);folderButton=Button("Добавить папку…","BatchAddFolder",ChooseFolder);removeButton=Button("Убрать выбранные","BatchRemove",()=>{foreach(var row in grid.SelectedItems.Cast<BatchItem>().ToArray())items.Remove(row);Refresh();});clearButton=Button("Очистить очередь","BatchClear",()=>{items.Clear();Refresh();});
        sources.Children.Add(filesButton);sources.Children.Add(folderButton);sources.Children.Add(recursive);sources.Children.Add(removeButton);sources.Children.Add(clearButton);top.Children.Add(sources);
        count.Margin=new Thickness(0,0,0,8);top.Children.Add(count);
        issues.Foreground=AppTheme.Muted;issues.MaxHeight=42;issues.Margin=new Thickness(0,0,0,5);top.Children.Add(issues);

        var bottom=new StackPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var actions=new WrapPanel{Margin=new Thickness(0,0,0,10)};startButton=Button("Сжать очередь","BatchStart",Start);startButton.Background=AppTheme.Accent;startButton.Foreground=AppTheme.Background;startButton.BorderBrush=AppTheme.Accent;startButton.FontWeight=FontWeights.Bold;
        cancelButton=Button("Остановить","BatchCancel",Cancel);actions.Children.Add(startButton);actions.Children.Add(cancelButton);bottom.Children.Add(actions);bottom.Children.Add(status);bottom.Children.Add(progress);
        bottom.Children.Add(new TextBlock{Text="Vibecoded by Kykystas",FontSize=11,Foreground=AppTheme.Muted,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,5,0,0)});
        ConfigureGrid();root.Children.Add(grid);
        audio.SelectionChanged+=(s,e)=>Refresh();limit.TextChanged+=(s,e)=>Refresh();folder.TextChanged+=(s,e)=>Refresh();items.CollectionChanged+=(s,e)=>{if(!addingRows)Refresh();};grid.SelectionChanged+=(s,e)=>{if(!addingRows)Refresh();};
        AllowDrop=true;
        PreviewDragOver+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=!Running?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}};
        PreviewDrop+=async(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Handled=true;if(!Running)await AddPaths((string[])e.Data.GetData(DataFormats.FileDrop));}};
        Closing+=(s,e)=>{if(Running){e.Cancel=true;Cancel();status.Text="Остановка… Дождитесь завершения и закройте окно.";}};
        Loaded+=async(s,e)=>{var paths=initial==null?new string[0]:initial.ToArray();if(paths.Length>0)await AddPaths(paths);};
        Refresh();
    }
    static FrameworkElement Field(string name,UIElement control)
    {
        var p=new StackPanel();var title=Label(name);title.Foreground=AppTheme.Muted;title.FontSize=12;title.Margin=new Thickness(0,0,0,6);p.Children.Add(title);p.Children.Add(control);return p;
    }
    void ConfigureGrid()
    {
        Id(grid,"BatchQueue","Очередь видео");grid.ItemsSource=items;grid.AutoGenerateColumns=false;grid.IsReadOnly=true;grid.CanUserAddRows=false;grid.CanUserDeleteRows=false;grid.CanUserSortColumns=false;grid.SelectionMode=DataGridSelectionMode.Extended;
        grid.Background=AppTheme.Background;grid.Foreground=AppTheme.Ink;grid.BorderBrush=AppTheme.Border;grid.BorderThickness=new Thickness(1);grid.RowHeaderWidth=0;grid.HeadersVisibility=DataGridHeadersVisibility.Column;grid.GridLinesVisibility=DataGridGridLinesVisibility.Horizontal;grid.HorizontalGridLinesBrush=AppTheme.Border;
        var rows=new Style(typeof(DataGridRow));rows.Setters.Add(new Setter(Control.BackgroundProperty,AppTheme.Background));rows.Setters.Add(new Setter(Control.ForegroundProperty,AppTheme.Ink));rows.Setters.Add(new Setter(Control.MinHeightProperty,38.0));
        var selected=new Trigger{Property=DataGridRow.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Control.BackgroundProperty,AppTheme.Selected));rows.Triggers.Add(selected);grid.RowStyle=rows;
        var cells=new Style(typeof(DataGridCell));cells.Setters.Add(new Setter(Control.BackgroundProperty,System.Windows.Media.Brushes.Transparent));cells.Setters.Add(new Setter(Control.ForegroundProperty,AppTheme.Ink));cells.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(0)));cells.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8)));
        var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};focus.Setters.Add(new Setter(Control.BorderBrushProperty,AppTheme.Ink));focus.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(2)));cells.Triggers.Add(focus);grid.CellStyle=cells;
        var header=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));header.Setters.Add(new Setter(Control.BackgroundProperty,AppTheme.Surface));header.Setters.Add(new Setter(Control.ForegroundProperty,AppTheme.Muted));header.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,10,8,10)));grid.ColumnHeaderStyle=header;
        AddColumn("Видео","Name",new DataGridLength(3,DataGridLengthUnitType.Star),"Source");AddColumn("Состояние","Status",new DataGridLength(4,DataGridLengthUnitType.Star),"Status");AddColumn("Прогресс","Progress",new DataGridLength(85),null);AddColumn("Результат","Size",new DataGridLength(100),"Target");
    }
    void AddColumn(string name,string property,DataGridLength width,string tooltip)
    {
        var text=new Style(typeof(TextBlock));text.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(8,9,8,9)));text.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));if(tooltip!=null)text.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding(tooltip)));
        grid.Columns.Add(new DataGridTextColumn{Header=name,Binding=new Binding(property),Width=width,ElementStyle=text});
    }
    BatchOptions Options()
    {
        double mb;if(!Double.TryParse(limit.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out mb)||!TimeText.Finite(mb)||mb<.1||mb>10000)throw new Exception("Лимит: от 0,1 до 10000 МБ.");
        string path=folder.Text.Trim();if(!Path.IsPathRooted(path)||File.Exists(path))throw new Exception("Укажите полный путь к папке результатов.");
        return new BatchOptions{LimitBytes=(long)Math.Floor(mb*1000000),Folder=Path.GetFullPath(path),Audio=(BatchAudio)audio.SelectedIndex,AudioBitrate=AudioRates[Math.Max(0,audioBitrate.SelectedIndex)],Suffix=L.English?"_compressed":"_сжато"};
    }
    void Refresh()
    {
        if(startButton==null)return;
        bool valid=true;try{Options();}catch{valid=false;}
        startButton.IsEnabled=!Running&&valid&&items.Any(x=>!x.Completed);cancelButton.IsEnabled=Running;
        filesButton.IsEnabled=folderButton.IsEnabled=destinationButton.IsEnabled=clearButton.IsEnabled=limit.IsEnabled=folder.IsEnabled=audio.IsEnabled=recursive.IsEnabled=!Running;
        removeButton.IsEnabled=!Running&&grid.SelectedItems.Count>0;
        audioBitrate.IsEnabled=!Running&&audio.SelectedIndex!=(int)BatchAudio.None;
        UpdateCount();
        if(!valid&&!Running)status.Text="Введите лимит 0,1–10000 МБ и полный путь к папке результатов.";
        else if(!Running&&status.Text.StartsWith(L.T("Введите лимит")))status.Text="Параметры готовы. Добавьте видео или запустите очередь.";
    }
    void UpdateCount(){count.Text="В очереди: "+items.Count+" · Готово: "+items.Count(x=>x.Completed)+" · Ошибок: "+items.Count(x=>x.Failed);}
    async Task AddPaths(IEnumerable<string> paths)
    {
        if(Running)return;var job=new CancellationTokenSource();scanJob=job;progress.IsIndeterminate=true;status.Text="Поиск видео…";Refresh();
        try
        {
            bool include=recursive.IsChecked==true;string excluded=folder.Text;
            var selection=await Task.Run(()=>BatchService.Collect(paths,include,job.Token,excluded));
            var existing=new HashSet<string>(items.Select(x=>x.Source),StringComparer.OrdinalIgnoreCase);int added=0;
            addingRows=true;foreach(string file in selection.Files)if(existing.Add(file)){items.Add(new BatchItem(file));added++;}addingRows=false;
            issues.Text=selection.Issues.Count==0?"":"Пропущено путей: "+selection.Issues.Count+". "+selection.Issues[0];issues.ToolTip=String.Join("\n",selection.Issues);
            status.Text=added>0?"Добавлено видео: "+added+". Нажмите «Сжать очередь».":"Новых видео не найдено. Повторы не добавляются.";
        }
        catch(OperationCanceledException){status.Text="Добавление отменено.";}
        catch(Exception ex){status.Text="Не удалось добавить видео: "+ex.Message;}
        finally{addingRows=false;scanJob=null;job.Dispose();progress.IsIndeterminate=false;Refresh();}
    }
    async void ChooseFiles()
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Title=L.T("Добавить видео в очередь"),Multiselect=true,Filter=L.T("Видео|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v;*.wmv;*.mpg;*.mpeg;*.mts;*.m2ts;*.ts;*.ogv;*.flv;*.3gp|Все файлы|*.*")};
        if(dialog.ShowDialog(this)==true)await AddPaths(dialog.FileNames);
    }
    async void ChooseFolder(){string path=PickFolder(this,"","Папка с исходными видео");if(path!=null)await AddPaths(new[]{path});}
    void ChooseDestination(){string path=PickFolder(this,folder.Text,"Папка для сжатых видео");if(path!=null)folder.Text=path;}
    sealed class NativeOwner:System.Windows.Forms.IWin32Window{public IntPtr Handle{get;private set;}public NativeOwner(IntPtr handle){Handle=handle;}}
    internal static string PickFolder(Window owner,string current,string description)
    {
        using(var dialog=new System.Windows.Forms.FolderBrowserDialog{SelectedPath=Directory.Exists(current)?current:"",Description=L.T(description)})
            return dialog.ShowDialog(new NativeOwner(new WindowInteropHelper(owner).Handle))==System.Windows.Forms.DialogResult.OK?dialog.SelectedPath:null;
    }
    public void Cancel(){if(runJob!=null)runJob.Cancel();if(scanJob!=null)scanJob.Cancel();}
    async void Start()
    {
        if(Running)return;BatchOptions options;try{options=Options();}catch(Exception ex){status.Text=ex.Message;return;}
        var job=new CancellationTokenSource();runJob=job;progress.Value=0;Refresh();
        try
        {
            var report=await BatchService.Run(items.ToList(),options,job.Token,(value,message)=>{progress.Value=value;status.Text=message;UpdateCount();});
            status.Text=(report.Canceled?"Очередь остановлена":"Очередь завершена")+" · Сохранено: "+report.Success+" · Ошибок: "+report.Errors+(report.Canceled?". Готовые файлы сохранены; можно продолжить очередь.":"");
        }
        catch(Exception ex){status.Text="Не удалось обработать очередь: "+ex.Message;}
        finally{runJob=null;job.Dispose();Refresh();}
    }
}

partial class PlayerWindow
{
    Button batchButton;
    BatchWindow batchWindow;
    void OpenBatch(IEnumerable<string> paths)
    {
        if(busy||loading||audioPending){Message("Дождитесь завершения текущей операции.");return;}
        long bytes;try{bytes=LimitBytes;}catch{bytes=(long)(preferences.LimitMB*1000000);}
        player.Pause();playing=false;openingPlay=false;RequestStill();UpdateTransport();
        batchWindow=new BatchWindow(this,paths,bytes,Path.Combine(preferences.Folder,L.T("Сжатые видео")),SelectedAudioBitrate);batchWindow.ShowDialog();batchWindow=null;
    }
    public async Task OpenInputs(string[] paths)
    {
        if(paths==null||paths.Length==0)return;
        if(paths.Length>1||Directory.Exists(paths[0]))OpenBatch(paths);else await LoadVideo(paths[0]);
    }
}
