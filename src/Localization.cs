using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

static class L
{
    static readonly List<KeyValuePair<string,string>> forward=Load();
    static readonly List<KeyValuePair<string,string>> backward=forward.Select(x=>new KeyValuePair<string,string>(x.Value,x.Key)).OrderByDescending(x=>x.Key.Length).ToList();
    static readonly List<Entry> watched=new List<Entry>();
    static readonly DependencyProperty Tracked=DependencyProperty.RegisterAttached("Tracked",typeof(bool),typeof(L),new PropertyMetadata(false));
    static bool initialized;
    public static bool English {get;private set;}
    public static event EventHandler Changed;
    sealed class Entry {public WeakReference Target;public DependencyProperty Property;public bool Updating;}
    static List<KeyValuePair<string,string>> Load()
    {
        var pairs=new List<KeyValuePair<string,string>>();
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("VideoCompressor.English"))
        {
            if(stream==null)throw new InvalidOperationException("Missing English translation resource.");
            using(var reader=new StreamReader(stream))
            {
                string line;while((line=reader.ReadLine())!=null){int tab=line.IndexOf('\t');if(tab>0)pairs.Add(new KeyValuePair<string,string>(line.Substring(0,tab),line.Substring(tab+1)));}
            }
        }
        return pairs.OrderByDescending(x=>x.Key.Length).ToList();
    }
    public static string T(string text){return Translate(text,English);}
    public static string Translate(string text,bool english)
    {
        if(String.IsNullOrEmpty(text)||text=="imPRESSED"||text=="Язык / Language")return text;
        // Source paths, filenames and track metadata are user data, not UI copy.
        if(Regex.IsMatch(text,@"^(?:[a-zA-Z]:[\\/]|\\\\)") || (!text.Contains("|")&&!text.Contains("\n")&&Regex.IsMatch(text,@"^[^\r\n]*\.(?:mp4|mkv|mov|avi|webm|m4v|wmv|mpg|mpeg|mts|m2ts|ts|ogv|flv|3gp|txt|ico)$",RegexOptions.IgnoreCase)))return text;
        var progress=Regex.Match(text,@"^(\d+ / \d+ · )(.*)( · )([^·]+)$");
        if(progress.Success)return progress.Groups[1].Value+progress.Groups[2].Value+progress.Groups[3].Value+Translate(progress.Groups[4].Value,english);
        var track=Regex.Match(text,@"^(?:Дорожка|Track) (\d+)(.*)$");
        if(track.Success)return (english?"Track ":"Дорожка ")+track.Groups[1].Value+track.Groups[2].Value;
        var mix=Regex.Match(text,@"^(?:Объединить дорожки|Mix tracks) (\d+) \+ (\d+)$");
        if(mix.Success)return (english?"Mix tracks ":"Объединить дорожки ")+mix.Groups[1].Value+" + "+mix.Groups[2].Value;
        var path=Regex.Match(text,@"[a-zA-Z]:[\\/]|\\\\");
        if(path.Success)return TranslatePlain(text.Substring(0,path.Index),english)+text.Substring(path.Index);
        return String.Join("\n",text.Split('\n').Select(line=>
        {
            var meta=Regex.Match(line,@"^(?:Дорожка|Track) (\d+)(.*)$");
            return meta.Success?(english?"Track ":"Дорожка ")+meta.Groups[1].Value+meta.Groups[2].Value:TranslatePlain(line,english);
        }));
    }
    static string TranslatePlain(string text,bool english)
    {
        if(!english&&forward.Any(x=>x.Key==text))return text;
        // Match original spans once so a long translated phrase is not translated again as fragments.
        var pairs=english?forward:backward;
        if(!pairs.Any(x=>text.Contains(x.Key)))return text;
        string pattern=String.Join("|",pairs.Select(x=>Regex.Escape(x.Key)));
        return Regex.Replace(text,pattern,m=>pairs.First(x=>x.Key==m.Value).Value);
    }
    public static void Initialize()
    {
        if(initialized)return;initialized=true;
        EventManager.RegisterClassHandler(typeof(FrameworkElement),FrameworkElement.LoadedEvent,new RoutedEventHandler(Loaded),true);
    }
    static void Loaded(object sender,RoutedEventArgs args)
    {
        var element=sender as FrameworkElement;
        if(element is Window)TrackTree(element,new HashSet<DependencyObject>());else Track(element);
    }
    static void TrackTree(DependencyObject node,HashSet<DependencyObject> seen)
    {
        if(node==null||!seen.Add(node))return;
        Track(node as FrameworkElement);
        foreach(object child in LogicalTreeHelper.GetChildren(node))TrackTree(child as DependencyObject,seen);
        if(node is System.Windows.Media.Visual)for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);i++)TrackTree(System.Windows.Media.VisualTreeHelper.GetChild(node,i),seen);
    }
    public static void Localize(DependencyObject node){TrackTree(node,new HashSet<DependencyObject>());}
    static void Track(FrameworkElement element)
    {
        if(element==null||(bool)element.GetValue(Tracked))return;element.SetValue(Tracked,true);
        var text=element as TextBlock;
        if(text!=null)
        {
            var binding=BindingOperations.GetBinding(text,TextBlock.TextProperty);
            string path=binding==null||binding.Path==null?null:binding.Path.Path;
            if(path!="Name"&&path!="Source"&&path!="Target")Observe(element,TextBlock.TextProperty);
        }
        if(element is ContentControl)Observe(element,ContentControl.ContentProperty);
        if(element is HeaderedContentControl)Observe(element,HeaderedContentControl.HeaderProperty);
        var combo=element as ComboBox;
        if(combo!=null)
        {
            Action generated=()=>combo.Dispatcher.BeginInvoke(new Action(()=>Localize(combo)),System.Windows.Threading.DispatcherPriority.Loaded);
            combo.Loaded+=(s,e)=>generated();
            combo.SelectionChanged+=(s,e)=>generated();combo.DropDownOpened+=(s,e)=>generated();
            combo.ItemContainerGenerator.StatusChanged+=(s,e)=>{if(combo.ItemContainerGenerator.Status==System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)generated();};
        }
        var grid=element as DataGrid;
        if(grid!=null)grid.LoadingRow+=(s,e)=>grid.Dispatcher.BeginInvoke(new Action(()=>Localize(e.Row)),System.Windows.Threading.DispatcherPriority.Loaded);
        if(element is Window){Observe(element,Window.TitleProperty);((Window)element).Closed+=(s,e)=>watched.RemoveAll(x=>!x.Target.IsAlive);}
        Observe(element,FrameworkElement.ToolTipProperty);Observe(element,AutomationProperties.NameProperty);Observe(element,AutomationProperties.HelpTextProperty);Observe(element,AutomationProperties.ItemStatusProperty);
    }
    static void Observe(DependencyObject target,DependencyProperty property)
    {
        var descriptor=DependencyPropertyDescriptor.FromProperty(property,target.GetType());if(descriptor==null)return;
        var entry=new Entry{Target=new WeakReference(target),Property=property};watched.Add(entry);
        descriptor.AddValueChanged(target,(s,e)=>Refresh(entry));Refresh(entry);
    }
    static void Refresh(Entry entry)
    {
        if(entry.Updating)return;var target=entry.Target.Target as DependencyObject;if(target==null)return;
        string text=target.GetValue(entry.Property) as string;if(text==null)return;string translated=T(text);if(translated==text)return;
        try{entry.Updating=true;target.SetCurrentValue(entry.Property,translated);}finally{entry.Updating=false;}
    }
    public static void SetLanguage(string language)
    {
        bool english=language=="en";if(English==english)return;English=english;
        CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(english?"en":"ru");
        if(Application.Current!=null)foreach(Window window in Application.Current.Windows)TrackTree(window,new HashSet<DependencyObject>());
        foreach(var entry in watched.ToArray())Refresh(entry);watched.RemoveAll(x=>!x.Target.IsAlive);
        var handler=Changed;if(handler!=null)handler(null,EventArgs.Empty);
    }
    public static ComboBox LanguageBox()
    {
        var box=new ComboBox{Width=70,MinHeight=34,Margin=new Thickness(3),VerticalAlignment=VerticalAlignment.Center};box.Items.Add("RU");box.Items.Add("EN");box.SelectedIndex=English?1:0;bool syncing=false;
        AutomationProperties.SetAutomationId(box,"Language");AutomationProperties.SetName(box,"Язык / Language");
        box.SelectionChanged+=(s,e)=>{if(!syncing)SetLanguage(box.SelectedIndex==1?"en":"ru");};
        EventHandler changed=(s,e)=>{syncing=true;box.SelectedIndex=English?1:0;syncing=false;};Changed+=changed;box.Unloaded+=(s,e)=>Changed-=changed;return box;
    }
}
