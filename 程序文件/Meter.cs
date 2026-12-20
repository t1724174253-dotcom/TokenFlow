using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using Forms = System.Windows.Forms;
using Draw = System.Drawing;

public class Row {
    public string platform, hour, model;
    public long total, raw, hit, output, missing, calls;
    public long @out { get { return output; } set { output=value; } }
    public double cost;
}
public class Slice {
    public string platform, day;
    public int slot;
    public long total, calls;
    public double cost;
}
public class CustomPlatformItem {
    public string key, name, accent, path;
}
class PlatformDef {
    public string key, name, accent, hint;
    public bool isCustom;
    public PlatformDef(string k,string n,string a,string h,bool c) {
        key=k;name=n;accent=a;hint=h;isCustom=c;
    }
}
public class ModelPriceInfo {
    public string source, matched;
    public double[] rate;
}
public class Report {
    public Dictionary<string,int> files;
    public int errors;
    public bool zstd=true, skippedZstd=false;
    public List<Row> rows;
    public List<Slice> slices;
    public Dictionary<string,ModelPriceInfo> modelPricing;
}
class Totals {
    public long total,raw,hit,output,missing,calls;
    public double cost;
    public Totals(IEnumerable<Row> rs) {
        foreach(var r in rs) {
            calls+=r.calls; total+=r.total; raw+=r.raw; hit+=r.hit;
            output+=r.output; missing+=r.missing; cost+=r.cost;
        }
    }
    public double HitRatio { get {return raw+hit==0?0:(double)hit/(raw+hit);} }
    public string Rate { get {return raw+hit==0?"—":HitRatio.ToString("P1");} }
}
partial class Meter : Window {
    const string mint="#59E1C0", purple="#B4A0FF", ink="#F2F5F9", soft="#CBD5E3", muted="#9BA8BE", dim="#6E7E96", card="#162030", bg="#0B1018";
    readonly StackPanel content=new StackPanel();
    readonly Border greenDot=new Border {Width=7,Height=7,CornerRadius=new CornerRadius(4),Background=ColorOf("#293445"),Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};
    readonly Border yellowDot=new Border {Width=7,Height=7,CornerRadius=new CornerRadius(4),Background=ColorOf("#293445"),VerticalAlignment=VerticalAlignment.Center};
    readonly Border statusDots=new Border {Background=Brushes.Transparent,Padding=new Thickness(4,6,4,6),Margin=new Thickness(8,2,0,0),VerticalAlignment=VerticalAlignment.Center};
    RadialGradientBrush heroGlow1,heroGlow2;
    readonly List<AnimationClock> auroraClocks=new List<AnimationClock>();

    void SetupAurora() {
        heroGlow1=new RadialGradientBrush((Color)ColorConverter.ConvertFromString("#2E59E1C0"),(Color)ColorConverter.ConvertFromString("#0059E1C0"));
        heroGlow1.RadiusX=0.52;heroGlow1.RadiusY=0.95;
        heroGlow2=new RadialGradientBrush((Color)ColorConverter.ConvertFromString("#248F7BFF"),(Color)ColorConverter.ConvertFromString("#008F7BFF"));
        heroGlow2.RadiusX=0.50;heroGlow2.RadiusY=0.95;
        var ease=new SineEase{EasingMode=EasingMode.EaseInOut};
        Action<RadialGradientBrush,Point,Point,double> bind=(b,fromPt,toPt,sec)=>{
            var anim=new PointAnimation(fromPt,toPt,new Duration(TimeSpan.FromSeconds(sec))) {
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=ease
            };
            Timeline.SetDesiredFrameRate(anim,30);
            var c1=anim.CreateClock();
            var c2=anim.CreateClock();
            b.ApplyAnimationClock(RadialGradientBrush.CenterProperty,c1);
            b.ApplyAnimationClock(RadialGradientBrush.GradientOriginProperty,c2);
            auroraClocks.Add(c1);
            auroraClocks.Add(c2);
        };
        bind(heroGlow1,new Point(0.06,0.14),new Point(0.90,0.86),11);
        bind(heroGlow2,new Point(0.92,0.82),new Point(0.12,0.16),14);
    }
    void UpdateAuroraState() {
        bool active=IsVisible && WindowState!=WindowState.Minimized && !quit;
        foreach(var c in auroraClocks) {
            if(c.Controller==null)continue;
            if(active) c.Controller.Resume();
            else c.Controller.Pause();
        }
    }

    void SetSyncState(int state,string tip) {
        bool ok=state==1, warn=state==2;
        greenDot.Background=ColorOf(ok?mint:"#293445");
        greenDot.Effect=ok?new DropShadowEffect{BlurRadius=8,ShadowDepth=0,Opacity=.85,Color=(Color)ColorConverter.ConvertFromString(mint)}:null;
        yellowDot.Background=ColorOf(warn?"#FFBA78":"#293445");
        yellowDot.Effect=warn?new DropShadowEffect{BlurRadius=8,ShadowDepth=0,Opacity=.85,Color=(Color)ColorConverter.ConvertFromString("#FFBA78")}:null;
        statusDots.ToolTip=tip;
    }

    readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
    readonly DispatcherTimer timer=new DispatcherTimer();
    Process worker;
    Report report;
    int scope=3;
    int sortCol=0;
    bool sortAsc=false;
    bool busy,quit,cny,chartMoney,chartHeatmap;
    double fx;
    DateTime started;
    static Brush ColorOf(string code) {
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(code);
        b.Freeze();return b;
    }
    static TextBlock Text(string label,double size=13,string color=ink,bool bold=false) {
        return new TextBlock {Text=label, FontSize=size,Foreground=ColorOf(color),
            FontWeight=bold?FontWeights.Medium:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static TextBlock NumText(string label,double size=13,string color=ink,bool bold=false) {
        var tb=Text(label,size,color,false);
        if(bold) tb.FontWeight=FontWeights.SemiBold;
        Typography.SetNumeralAlignment(tb,FontNumeralAlignment.Tabular);
        return tb;
    }
    static Grid Columns(params double[] widths) {
        var g=new Grid();
        foreach(double w in widths) g.ColumnDefinitions.Add(new ColumnDefinition {
            Width=w==0?GridLength.Auto:new GridLength(w,GridUnitType.Star)});
        return g;
    }
    static void Put(Grid grid,int index,UIElement element) {
        Grid.SetColumn(element,index);grid.Children.Add(element);
    }
    static Border Box(UIElement child,string color=card,int padding=18) {
        return new Border {Background=ColorOf(color),CornerRadius=new CornerRadius(12),
            Padding=new Thickness(padding),Child=child};
    }
    static Border Dot(string colorHex,double size=8) {
        return new Border {Width=size,Height=size,CornerRadius=new CornerRadius(size/2.0),
            Background=ColorOf(colorHex),VerticalAlignment=VerticalAlignment.Center};
    }
    static Button Btn(string title,Action action,int radius=8) {
        var b=new Button {Content=title,Background=ColorOf("#243246"),Foreground=ColorOf(soft),
            BorderThickness=new Thickness(0),Padding=new Thickness(13,7,13,7),FontSize=13,
            Margin=new Thickness(4,0,0,0),Cursor=System.Windows.Input.Cursors.Hand};
        b.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
            "<Border CornerRadius='"+radius+"' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>" +
            "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
            "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Opacity' Value='0.88'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        b.Click+=(s,e)=>action();return b;
    }
    static string N(long n) {return n.ToString("N0");}
    static string Compact(double n,bool isMoney,string sym) {
        if(n<=0) return isMoney?sym+"0":"0";
        if(isMoney) {
            if(n>=1000) return sym+(n/1000.0).ToString("0.#")+"K";
            if(n>=100) return sym+n.ToString("0");
            if(n>=10) return sym+n.ToString("0.0");
            return sym+n.ToString("0.00");
        }
        if(n>=1e9) return (n/1e9).ToString("0.##")+"B";
        if(n>=1e6) return (n/1e6).ToString("0.##")+"M";
        if(n>=1e3) return (n/1e3).ToString("0.#")+"K";
        return ((long)n).ToString("N0");
    }
    string Money(double value) {return cny && fx==0?"—":(cny?"¥":"$")+(value*(cny?fx:1)).ToString("N2");}
    static DateTime Now {get {return DateTime.UtcNow.AddHours(8);}}
    static string ResolveDataDir() {
        string appDir=Path.GetDirectoryName(typeof(Meter).Assembly.Location);
        if(File.Exists(Path.Combine(appDir,"显示平台.txt")) ||
           File.Exists(Path.Combine(appDir,"人民币行情.txt")) ||
           File.Exists(Path.Combine(appDir,"数据目录.json"))) {
            return appDir;
        }
        try {
            string probe=Path.Combine(appDir,".tf_probe_"+Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe,"");
            File.Delete(probe);
            return appDir;
        } catch {}
        string localDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TokenFlow");
        try {Directory.CreateDirectory(localDir);} catch {}
        return localDir;
    }
    readonly string dataDir=ResolveDataDir();
    static readonly PlatformDef[] builtinPlatforms={
        new PlatformDef("C","Codex",mint,"~/.codex",false),
        new PlatformDef("A","Antigravity",purple,"~/.gemini/antigravity/brain",false),
        new PlatformDef("W","WorkBuddy","#FFBA78","~/.workbuddy/projects",false),
        new PlatformDef("D","DeepSeek Harness","#78B7FF","~/.dsh/sessions",false),
        new PlatformDef("Q","Qoder","#F4DB78","~/.qoder/projects",false),
        new PlatformDef("L","Claude Code","#F293AE","~/.claude/projects",false),
        new PlatformDef("G","Gemini CLI","#5CE1E6","~/.gemini/tmp",false),
        new PlatformDef("O","OpenCode","#9EE06F","~/.local/share/opencode",false),
        new PlatformDef("R","Cline / Roo Code","#E598FF","%APPDATA%\\Code\\...\\tasks",false)
    };
    static readonly string[] customPalette={mint,purple,"#FFBA78","#78B7FF","#F4DB78","#F293AE","#5CE1E6","#9EE06F"};
    readonly List<PlatformDef> allPlatforms=new List<PlatformDef>();
    List<CustomPlatformItem> customItems=new List<CustomPlatformItem>();
    string selectionPath {get{return Path.Combine(dataDir,"显示平台.txt");}}
    string pathsFile {get{return Path.Combine(dataDir,"数据目录.json");}}
    string customPlatformsFile {get{return Path.Combine(dataDir,"自定义平台.json");}}
    HashSet<string> visible=new HashSet<string>();
    bool hasSavedPlatforms;

    List<CustomPlatformItem> LoadCustomPlatforms() {
        var list=new List<CustomPlatformItem>();
        try {
            if(File.Exists(customPlatformsFile)) {
                var raw=new JavaScriptSerializer().Deserialize<List<CustomPlatformItem>>(File.ReadAllText(customPlatformsFile,Encoding.UTF8));
                if(raw!=null) {
                    foreach(var x in raw) {
                        if(x!=null && !string.IsNullOrWhiteSpace(x.key) && !string.IsNullOrWhiteSpace(x.name) && !string.IsNullOrWhiteSpace(x.path)) {
                            x.key=x.key.Trim();
                            x.name=x.name.Trim();
                            x.path=x.path.Trim();
                            x.accent=string.IsNullOrWhiteSpace(x.accent)?mint:x.accent.Trim();
                            list.Add(x);
                        }
                    }
                }
            }
        } catch {}
        return list;
    }
    bool SaveCustomPlatforms(List<CustomPlatformItem> list) {
        try {
            if(list.Count==0) {
                if(File.Exists(customPlatformsFile)) File.Delete(customPlatformsFile);
            } else {
                Directory.CreateDirectory(dataDir);
                string json=new JavaScriptSerializer().Serialize(list);
                File.WriteAllText(customPlatformsFile,json,new UTF8Encoding(false));
            }
            RebuildPlatforms();
            return true;
        } catch(Exception e) {
            MessageBox.Show("无法保存自定义平台："+e.Message);
            return false;
        }
    }
    void RebuildPlatforms() {
        allPlatforms.Clear();
        allPlatforms.AddRange(builtinPlatforms);
        customItems=LoadCustomPlatforms();
        foreach(var cp in customItems) {
            allPlatforms.Add(new PlatformDef(cp.key,cp.name,cp.accent,cp.path,true));
        }
    }
    int IndexOfPlatform(string key) {
        for(int i=0;i<allPlatforms.Count;i++) if(allPlatforms[i].key==key)return i;
        return -1;
    }
    PlatformDef FindPlatform(string key) {
        int idx=IndexOfPlatform(key);
        return idx>=0?allPlatforms[idx]:new PlatformDef(key,key,muted,"",true);
    }
    int FileCount(string key) {
        int n;
        return report!=null && report.files!=null && report.files.TryGetValue(key,out n)?n:0;
    }

    DateTime lastUpdate;
    void LoadPlatforms() {
        RebuildPlatforms();
        var validKeys=new HashSet<string>(allPlatforms.Select(p=>p.key));
        visible=new HashSet<string>(validKeys);
        try {
            if(File.Exists(selectionPath)) {
                var saved=new HashSet<string>(File.ReadAllLines(selectionPath).Where(validKeys.Contains));
                if(saved.Count!=0){visible=saved;hasSavedPlatforms=true;}
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    bool PersistVisible(HashSet<string> chosen) {
        string temp=selectionPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            Directory.CreateDirectory(dataDir);
            File.WriteAllLines(temp,allPlatforms.Where(p=>chosen.Contains(p.key)).Select(p=>p.key));
            if(File.Exists(selectionPath)) File.Replace(temp,selectionPath,null);
            else File.Move(temp,selectionPath);
            return true;
        } catch(Exception e) {
            MessageBox.Show("无法保存平台设置："+e.Message);
            return false;
        } finally {
            try {if(File.Exists(temp))File.Delete(temp);} catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }
    void SavePlatforms(HashSet<string> chosen) {
        if(chosen.Count==0)return;
        if(!PersistVisible(chosen))return;
        visible=new HashSet<string>(chosen);
        hasSavedPlatforms=true;
        filterKey=null;

        ClosePicker();
        DisplayReport();
    }
    void EditPlatforms() {
        var chosen=new HashSet<string>(visible);
        OpenModal(446);
        sheet.Children.Clear();
        var title=Columns(1,0);
        Put(title,0,Text("显示平台",18,soft,true));
        var cancel=Tile("×",ClosePicker,false,"Transparent",muted,8);
        cancel.Width=30;cancel.Height=30;cancel.FontSize=18;
        Put(title,1,cancel);
        sheet.Children.Add(title);
        var help=Text("首页、图表、费用和托盘用量只统计勾选的平台。",12,muted);
        help.Margin=new Thickness(0,6,0,12);
        sheet.Children.Add(help);

        var listPanel=new StackPanel();
        var buttons=new List<Button>();
        var summary=Text("",12,muted);
        var save=Tile("保存",()=>SavePlatforms(chosen),true,"Transparent",bg,8);
        save.Width=78;save.Height=34;
        var toggle=Tile("全选",()=>{},false,"Transparent",mint,8);
        toggle.Width=62;toggle.Height=34;
        var addCustom=Tile("+ 自定义",()=>EditPaths(true),false,"Transparent",soft,8);
        addCustom.Width=74;addCustom.Height=34;addCustom.Margin=new Thickness(0,0,4,0);
        addCustom.ToolTip="添加或管理其他 AI Agent 平台";

        Action update=()=>{
            for(int i=0;i<buttons.Count;i++) {
                var p=allPlatforms[i];
                bool on=chosen.Contains(p.key);
                var row=Columns(0,1,0,0);
                row.Width=360;
                var dot=Dot(p.accent,8);
                dot.Margin=new Thickness(10,0,12,0);
                Put(row,0,dot);Put(row,1,Text(p.name,13.5,on?soft:muted,true));
                int fc=FileCount(p.key);
                var countTag=Text(fc>0?fc+" 份":"未检测到",11,fc>0?muted:dim);
                countTag.Margin=new Thickness(8,0,10,0);
                Put(row,2,countTag);
                var check=Text(on?"✓":"",12,bg,true);
                check.HorizontalAlignment=HorizontalAlignment.Center;
                var mark=new Border {
                    Background=ColorOf(on?mint:"#243144"),
                    CornerRadius=new CornerRadius(6),
                    Width=20,Height=20,
                    Margin=new Thickness(0,0,10,0),
                    BorderBrush=ColorOf(on?mint:"#53657F"),
                    BorderThickness=new Thickness(1),
                    Child=check
                };
                Put(row,3,mark);
                buttons[i].Background=ColorOf(on?"#1E2E42":"#172231");
                buttons[i].BorderBrush=ColorOf(on?"#3B5770":"#27354A");
                buttons[i].Content=row;
            }
            summary.Text=chosen.Count==0?"请至少选一个":"已选 "+chosen.Count+" / "+allPlatforms.Count;
            summary.Foreground=ColorOf(chosen.Count==0?"#FFBA78":muted);
            save.IsEnabled=chosen.Count>0;save.Opacity=save.IsEnabled?1:.4;
            toggle.Content=chosen.Count==allPlatforms.Count?"清空":"全选";
        };
        for(int i=0;i<allPlatforms.Count;i++) {
            string key=allPlatforms[i].key;
            var b=Tile("",()=>{
                if(!chosen.Remove(key))chosen.Add(key);
                update();
            },false,"#172231",soft,10);
            b.Height=40;b.Margin=new Thickness(0,0,0,6);
            b.BorderThickness=new Thickness(1);
            buttons.Add(b);
            System.Windows.Automation.AutomationProperties.SetName(b,allPlatforms[i].name);
            listPanel.Children.Add(b);
        }
        var sv=new ScrollViewer {Content=listPanel,MaxHeight=296,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(0,0,-8,0)};
        listPanel.Margin=new Thickness(0,0,8,0);
        ApplyDarkScrollBar(sv);
        sheet.Children.Add(sv);

        toggle.Click+=(s,e)=>{
            if(chosen.Count==allPlatforms.Count)chosen.Clear();
            else chosen.UnionWith(allPlatforms.Select(p=>p.key));
            update();
        };
        var sep=new Border{Height=1,Background=ColorOf("#29374B"),Margin=new Thickness(0,10,0,12)};
        sheet.Children.Add(sep);
        var foot=Columns(1,0,0,0);
        Put(foot,0,summary);Put(foot,1,addCustom);Put(foot,2,toggle);Put(foot,3,save);
        sheet.Children.Add(foot);
        update();cancel.Focus();
    }
    void ShowMain() {
        Show();
        if(WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        Topmost=true;
        Activate();
        Topmost=false;
        Focus();
        RefreshData();
    }
    void ExitApp() {quit=true;Close();}
    readonly System.Threading.EventWaitHandle wakeEvent;
    public Meter() : this(null) {}
    public Meter(System.Threading.EventWaitHandle wake) {
        wakeEvent=wake;
        Title="TokenFlow";
        FontFamily=new FontFamily("Noto Sans SC, Segoe UI, Microsoft YaHei");
        Width=Math.Min(1140,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(880,SystemParameters.WorkArea.Height-28);
        MinWidth=800;MinHeight=540;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SetupTheme();
        SetupAurora();
        var dotsRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        dotsRow.Children.Add(greenDot);dotsRow.Children.Add(yellowDot);
        statusDots.Child=dotsRow;
        ToolTipService.SetInitialShowDelay(statusDots,120);
        SetSyncState(0,"正在扫描本地日志…");
        var dock=new DockPanel {Margin=new Thickness(24,18,24,16)};
        Content=windowFrame;
        windowFrame.Child=shell;
        var head=Columns(0,0,1,0,0,0,0);
        head.Margin=new Thickness(0,0,0,16);DockPanel.SetDock(head,Dock.Top);dock.Children.Add(head);
        SetupPicker(dock);
        SetupMenus(head);SetupHeader(head);LoadPlatforms();
        dock.Children.Add(MakeViewer());
        LoadRate();
        LoadOnlinePrices();
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开用量面板",null,(s,e)=>ShowMain());
        menu.Items.Add("立即刷新",null,(s,e)=>{FetchRate(true);RefreshData();});
        menu.Items.Add("退出监控",null,(s,e)=>ExitApp());
        tray.Icon=trayIcon;
        tray.Text="TokenFlow";tray.ContextMenuStrip=menu;
        tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left) ShowMain();};
        timer.Interval=TimeSpan.FromSeconds(30);timer.Tick+=(s,e)=>RefreshData();
        Loaded+=(s,e)=>{
            tray.Visible=true;timer.Start();RefreshData();
            if(wakeEvent!=null) {
                var listener=new System.Threading.Thread(()=>{
                    try {
                        while(!quit && wakeEvent.WaitOne()) {
                            if(quit) break;
                            Dispatcher.BeginInvoke(new Action(ShowMain));
                        }
                    } catch(ObjectDisposedException) {}
                });
                listener.IsBackground=true;
                listener.Start();
            }
        };
        IsVisibleChanged+=(s,e)=>UpdateAuroraState();
        StateChanged+=(s,e)=>UpdateAuroraState();
        Closing+=(s,e)=>{if(!quit){e.Cancel=true;Hide();}};
        Closed+=(s,e)=>{
            quit=true;timer.Stop();tray.Visible=false;tray.Dispose();trayIcon.Dispose();StopWorker();
            foreach(var c in auroraClocks){if(c.Controller!=null)try{c.Controller.Stop();}catch{}}
            if(wakeEvent!=null){try{wakeEvent.Set();wakeEvent.Dispose();}catch{}}
        };
    }
    string RateFile {get{return Path.Combine(dataDir,"人民币行情.txt");}}
    DateTime quoteTime,nextFetch;
    bool fetching,cached=true;
    TextBlock rateInfo;
    static readonly System.Globalization.CultureInfo inv=System.Globalization.CultureInfo.InvariantCulture;
    static string DownloadQuote() {
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
        var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://hq.sinajs.cn/list=fx_susdcny");
        req.Referer="https://finance.sina.com.cn/";
        req.UserAgent="Mozilla/5.0";
        req.Timeout=req.ReadWriteTimeout=8000;
        req.AllowAutoRedirect=false;
        req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        using(var res=req.GetResponse())
        using(var reader=new StreamReader(res.GetResponseStream(),Encoding.ASCII)) {
            var parts=reader.ReadLine().Split('"');
            if(parts.Length!=3 || parts[0]!="var hq_str_fx_susdcny=")throw new InvalidDataException();
            var row=parts[1].Split(',');
            return row[17]+" "+row[0]+"|"+row[8];
        }
    }
    bool ApplyQuote(string line) {
        var fields=line.Trim().Split('|');
        DateTime stamp;double value;
        if(fields.Length!=2 || !DateTime.TryParseExact(fields[0],"yyyy-MM-dd HH:mm:ss",inv,System.Globalization.DateTimeStyles.None,out stamp)
            || stamp<quoteTime || stamp>Now.AddMinutes(5) || stamp.Year<2020
            || !double.TryParse(fields[1],System.Globalization.NumberStyles.AllowDecimalPoint,inv,out value) || !(value>1 && value<20))return false;
        fx=value;quoteTime=stamp;return true;
    }
    void LoadRate() {
        try {if(File.Exists(RateFile))ApplyQuote(File.ReadAllText(RateFile));}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    string RateLabel() {
        if(fx==0)return fetching?"获取汇率中":"汇率不可用";
        return (cached?"缓存 ":"")+fx.ToString("F4")+" · "+quoteTime.ToString(quoteTime.Date==Now.Date?"HH:mm":"MM-dd HH:mm");
    }
    void ShowRate() {
        if(rateInfo!=null)rateInfo.Text=(fx==0?"暂无报价":"1 USD = "+fx.ToString("F4")+" CNY    ·    "+quoteTime.ToString("yyyy-MM-dd HH:mm:ss"))+
            (fetching?"    更新中":cached?(fx>0?"    已用缓存":"    获取失败"):"");
    }
    async void FetchRate(bool force) {
        if(fetching || (!force && DateTime.UtcNow<nextFetch))return;
        fetching=true;ShowRate();
        string data=null;
        try {data=await System.Threading.Tasks.Task.Run(new Func<string>(DownloadQuote));}catch(Exception){}
        fetching=false;
        if(quit)return;
        cached=data==null || !ApplyQuote(data);
        nextFetch=DateTime.UtcNow.AddMinutes(cached?1:5);
        if(!cached) {
            try {File.WriteAllText(RateFile,data);}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        ShowRate();DisplayReport();
    }
    string onlinePricesFile {get{return Path.Combine(dataDir,"在线单价.json");}}
    string customPricesFile {get{return Path.Combine(dataDir,"自定义单价.json");}}
    string priceSource="";
    DateTime priceUpdatedLocal, priceUpdatedUtc, nextPriceFetch;
    int priceCount;
    bool fetchingPrices, priceFetchFailed, rescanAfterBusy;
    TextBlock priceInfo;
    Button priceRefreshBtn;

    static void SaveAtomic(string path,string content) {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(temp,content,new UTF8Encoding(false));
            if(File.Exists(path)) File.Replace(temp,path,null);
            else File.Move(temp,path);
        } finally {
            try {if(File.Exists(temp))File.Delete(temp);} catch(IOException){} catch(UnauthorizedAccessException){}
        }
    }
    static string HttpGetUtf8(string url,int timeoutMs) {
        try {System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;} catch {}
        try {System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)12288;} catch {}
        var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
        req.UserAgent="TokenFlow/2.2";
        req.AutomaticDecompression=System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate;
        req.Timeout=req.ReadWriteTimeout=timeoutMs;
        req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        using(var res=req.GetResponse())
        using(var reader=new StreamReader(res.GetResponseStream(),Encoding.UTF8)) {
            return reader.ReadToEnd();
        }
    }
    static bool TryParseDoubleObj(object val,out double result) {
        result=0;
        if(val==null)return false;
        if(val is double){result=(double)val;return !double.IsNaN(result) && !double.IsInfinity(result);}
        if(val is decimal){result=(double)(decimal)val;return true;}
        if(val is int){result=(int)val;return true;}
        if(val is long){result=(long)val;return true;}
        if(val is float){result=(float)val;return !double.IsNaN(result) && !double.IsInfinity(result);}
        string s=val as string;
        if(string.IsNullOrWhiteSpace(s))return false;
        return double.TryParse(s.Trim(),System.Globalization.NumberStyles.Float,inv,out result) && !double.IsNaN(result) && !double.IsInfinity(result);
    }
    static Dictionary<string,double[]> ParseOpenRouterCatalog(string json) {
        var ser=new JavaScriptSerializer {MaxJsonLength=64000000};
        var root=ser.DeserializeObject(json) as IDictionary<string,object>;
        if(root==null || !root.ContainsKey("data"))return null;
        var list=root["data"] as System.Collections.IEnumerable;
        if(list==null)return null;
        var models=new Dictionary<string,double[]>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in list) {
            var d=item as IDictionary<string,object>;
            if(d==null || !d.ContainsKey("id") || !d.ContainsKey("pricing"))continue;
            string id=d["id"] as string;
            if(string.IsNullOrWhiteSpace(id))continue;
            id=id.Trim();
            if(id.StartsWith("~") || id.IndexOf(':')>=0)continue;
            var p=d["pricing"] as IDictionary<string,object>;
            if(p==null)continue;
            double inp,outp;
            if(!p.ContainsKey("prompt") || !TryParseDoubleObj(p["prompt"],out inp))continue;
            if(!p.ContainsKey("completion") || !TryParseDoubleObj(p["completion"],out outp))continue;
            if(inp<0 || outp<0 || inp>1 || outp>1)continue;
            double hit=inp;
            double parsedHit;
            if(p.ContainsKey("input_cache_read") && TryParseDoubleObj(p["input_cache_read"],out parsedHit) && parsedHit>=0 && parsedHit<=1) {
                hit=parsedHit;
            }
            double inM=Math.Round(inp*1e6,6);
            double hitM=Math.Round(hit*1e6,6);
            double outM=Math.Round(outp*1e6,6);
            if(!models.ContainsKey(id)) models[id]=new[]{inM,hitM,outM};
        }
        return models.Count>=50?models:null;
    }
    static Dictionary<string,double[]> ParseLiteLlmCatalog(string json) {
        var ser=new JavaScriptSerializer {MaxJsonLength=64000000};
        var root=ser.DeserializeObject(json) as IDictionary<string,object>;
        if(root==null)return null;
        var models=new Dictionary<string,double[]>(StringComparer.OrdinalIgnoreCase);
        foreach(var kv in root) {
            string id=kv.Key;
            if(string.IsNullOrWhiteSpace(id) || id=="sample_spec")continue;
            id=id.Trim();
            if(id.StartsWith("~"))continue;
            var p=kv.Value as IDictionary<string,object>;
            if(p==null)continue;
            if(p.ContainsKey("mode")) {
                string mode=p["mode"] as string;
                if(!string.IsNullOrEmpty(mode) && mode!="chat" && mode!="responses")continue;
            }
            double inp,outp;
            if(!p.ContainsKey("input_cost_per_token") || !TryParseDoubleObj(p["input_cost_per_token"],out inp))continue;
            if(!p.ContainsKey("output_cost_per_token") || !TryParseDoubleObj(p["output_cost_per_token"],out outp))continue;
            if(inp<0 || outp<0 || inp>1 || outp>1)continue;
            double hit=inp;
            double parsedHit;
            if(p.ContainsKey("cache_read_input_token_cost") && TryParseDoubleObj(p["cache_read_input_token_cost"],out parsedHit) && parsedHit>=0 && parsedHit<=1) {
                hit=parsedHit;
            }
            double inM=Math.Round(inp*1e6,6);
            double hitM=Math.Round(hit*1e6,6);
            double outM=Math.Round(outp*1e6,6);
            if(!models.ContainsKey(id)) models[id]=new[]{inM,hitM,outM};
        }
        return models.Count>=50?models:null;
    }
    static string DownloadOnlinePrices() {
        Dictionary<string,double[]> models=null;
        string source=null;
        try {
            string raw=HttpGetUtf8("https://openrouter.ai/api/v1/models",10000);
            models=ParseOpenRouterCatalog(raw);
            if(models!=null) source="OpenRouter";
        } catch {}
        if(models==null) {
            try {
                string raw=HttpGetUtf8("https://cdn.jsdelivr.net/gh/BerriAI/litellm@main/model_prices_and_context_window.json",10000);
                models=ParseLiteLlmCatalog(raw);
                if(models!=null) source="LiteLLM (jsDelivr)";
            } catch {}
        }
        if(models==null) {
            try {
                string raw=HttpGetUtf8("https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json",10000);
                models=ParseLiteLlmCatalog(raw);
                if(models!=null) source="LiteLLM (GitHub)";
            } catch {}
        }
        if(models==null || string.IsNullOrEmpty(source))return null;
        var utcNow=DateTime.UtcNow;
        var epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        long unixSec=(long)(utcNow-epoch).TotalSeconds;
        var payload=new Dictionary<string,object> {
            {"source",source},
            {"updated",utcNow.AddHours(8).ToString("yyyy-MM-dd HH:mm:ss",inv)},
            {"updatedUtc",unixSec},
            {"count",models.Count},
            {"models",models}
        };
        return new JavaScriptSerializer {MaxJsonLength=64000000}.Serialize(payload);
    }
    void ApplyOnlinePriceMeta(string json) {
        try {
            var root=new JavaScriptSerializer {MaxJsonLength=64000000}.DeserializeObject(json) as IDictionary<string,object>;
            if(root==null)return;
            string src=root.ContainsKey("source")?root["source"] as string:"";
            string upd=root.ContainsKey("updated")?root["updated"] as string:"";
            double cntD=0, utcD=0;
            if(root.ContainsKey("count")) TryParseDoubleObj(root["count"],out cntD);
            if(root.ContainsKey("updatedUtc")) TryParseDoubleObj(root["updatedUtc"],out utcD);
            if(cntD>0) priceCount=(int)cntD;
            if(!string.IsNullOrEmpty(src)) priceSource=src;
            DateTime parsedLocal;
            if(!string.IsNullOrEmpty(upd) && DateTime.TryParseExact(upd,"yyyy-MM-dd HH:mm:ss",inv,System.Globalization.DateTimeStyles.None,out parsedLocal)) {
                priceUpdatedLocal=parsedLocal;
            }
            if(utcD>0) {
                priceUpdatedUtc=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(utcD);
            }
        } catch {}
    }
    void LoadOnlinePrices() {
        try {
            if(File.Exists(onlinePricesFile)) {
                ApplyOnlinePriceMeta(File.ReadAllText(onlinePricesFile,Encoding.UTF8));
                if(priceCount>0 && priceUpdatedUtc>DateTime.MinValue) {
                    var age=DateTime.UtcNow-priceUpdatedUtc;
                    if(age<TimeSpan.FromHours(24) && age>TimeSpan.FromHours(-1)) {
                        nextPriceFetch=priceUpdatedUtc.AddHours(24);
                    }
                }
            }
        } catch(IOException){} catch(UnauthorizedAccessException){}
    }
    void ShowPriceStatus() {
        if(priceRefreshBtn!=null) {
            priceRefreshBtn.Content=fetchingPrices?"更新中…":"更新价目表";
            priceRefreshBtn.IsEnabled=!fetchingPrices;
            priceRefreshBtn.Opacity=fetchingPrices?0.6:1.0;
        }
        if(priceInfo==null)return;
        if(fetchingPrices) {
            priceInfo.Text="正在拉取在线模型价目表…";
            priceInfo.Foreground=ColorOf(mint);
        } else if(priceCount>0) {
            string upd=priceUpdatedLocal>DateTime.MinValue?priceUpdatedLocal.ToString("yyyy-MM-dd HH:mm:ss"):"";
            priceInfo.Text=String.Format("已收录 {0} 个模型  ·  {1}{2}{3}",
                priceCount,
                string.IsNullOrEmpty(priceSource)?"在线源":priceSource,
                string.IsNullOrEmpty(upd)?"":"  ·  "+upd,
                priceFetchFailed?"  ·  更新失败，已沿用缓存":"");
            priceInfo.Foreground=ColorOf(priceFetchFailed?"#FFBA78":mint);
        } else {
            priceInfo.Text=priceFetchFailed?"在线价目表暂不可用（可点击右侧重试或使用自定义单价）":"尚未拉取在线价目表（点击右侧立即获取）";
            priceInfo.Foreground=ColorOf(priceFetchFailed?"#FFBA78":muted);
        }
    }
    async void FetchPrices(bool force) {
        if(fetchingPrices || (!force && DateTime.UtcNow<nextPriceFetch))return;
        fetchingPrices=true;
        priceFetchFailed=false;
        ShowPriceStatus();
        string data=null;
        try {data=await System.Threading.Tasks.Task.Run(new Func<string>(DownloadOnlinePrices));} catch {}
        fetchingPrices=false;
        if(quit)return;
        if(string.IsNullOrEmpty(data)) {
            priceFetchFailed=true;
            nextPriceFetch=DateTime.UtcNow.AddMinutes(10);
            ShowPriceStatus();
            return;
        }
        try {
            SaveAtomic(onlinePricesFile,data);
        } catch(IOException){} catch(UnauthorizedAccessException){}
        ApplyOnlinePriceMeta(data);
        priceFetchFailed=false;
        nextPriceFetch=DateTime.UtcNow.AddHours(24);
        ShowPriceStatus();
        if(busy) rescanAfterBusy=true;
        else RefreshData();
    }
    Dictionary<string,double[]> LoadCustomPrices() {
        var map=new Dictionary<string,double[]>(StringComparer.OrdinalIgnoreCase);
        try {
            if(File.Exists(customPricesFile)) {
                var raw=new JavaScriptSerializer().DeserializeObject(File.ReadAllText(customPricesFile,Encoding.UTF8)) as IDictionary<string,object>;
                if(raw!=null) {
                    foreach(var kv in raw) {
                        string k=kv.Key==null?"":kv.Key.Trim().ToLowerInvariant();
                        if(k.Length==0)continue;
                        var arrObj=kv.Value as System.Collections.IEnumerable;
                        if(arrObj==null)continue;
                        var vals=new List<double>();
                        foreach(var el in arrObj) {
                            double d;
                            if(TryParseDoubleObj(el,out d) && d>=0) vals.Add(d);
                        }
                        if(vals.Count==3) map[k]=vals.ToArray();
                    }
                }
            }
        } catch {}
        return map;
    }
    bool SaveCustomPrices(Dictionary<string,double[]> map) {
        try {
            if(map.Count==0) {
                if(File.Exists(customPricesFile)) File.Delete(customPricesFile);
            } else {
                string json=new JavaScriptSerializer().Serialize(map);
                SaveAtomic(customPricesFile,json);
            }
            return true;
        } catch(Exception e) {
            MessageBox.Show("无法保存自定义单价："+e.Message);
            return false;
        }
    }
    static string FmtRate(double v) {
        if(v==0)return "0";
        if(v>=1)return v.ToString("0.###",inv);
        return v.ToString("0.######",inv);
    }
    void Settings() { Settings(false,null); }
    void Settings(bool startCustomTab,string prefillModel) {
        OpenModal(560);
        Action<bool,string> render=null;
        render=(customTab,prefill)=>{
            priceInfo=null;
            priceRefreshBtn=null;
            sheet.Children.Clear();
            var title=Columns(1,0);
            Put(title,0,Text("计价与价目表",18,soft,true));
            var cancel=Tile("×",ClosePicker,false,"Transparent",muted,8);
            cancel.Width=30;cancel.Height=30;cancel.FontSize=18;
            Put(title,1,cancel);
            sheet.Children.Add(title);

            var tabGrid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            var bOverview=Tile("汇率与价目表",()=>{if(customTab)render(false,null);},!customTab,"Transparent",!customTab?bg:muted,7);
            bOverview.Margin=new Thickness(2);bOverview.Height=29;
            var bCustom=Tile("自定义单价",()=>{if(!customTab)render(true,prefill);},customTab,"Transparent",customTab?bg:muted,7);
            bCustom.Margin=new Thickness(2);bCustom.Height=29;
            tabGrid.Children.Add(bOverview);tabGrid.Children.Add(bCustom);
            sheet.Children.Add(new Border {
                Background=ColorOf("#0D141F"),BorderBrush=ColorOf("#243247"),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(10),Padding=new Thickness(3),Margin=new Thickness(0,10,0,10),Child=tabGrid
            });

            if(!customTab) {
                // 卡片 1：汇率
                var rateCardContent=new StackPanel();
                var top=Columns(1,0);
                Put(top,0,Text("美元兑人民币  ·  自动更新",13.5,soft,true));
                var refreshBtn=Btn("更新汇率",()=>FetchRate(true),8);
                refreshBtn.Background=ColorOf("#223045");
                refreshBtn.BorderBrush=ColorOf("#364964");
                refreshBtn.BorderThickness=new Thickness(1);
                refreshBtn.Padding=new Thickness(12,4,12,4);
                refreshBtn.FontSize=12;
                Put(top,1,refreshBtn);
                rateCardContent.Children.Add(top);

                rateInfo=NumText("",13,mint,true);
                rateInfo.Margin=new Thickness(0,6,0,4);
                rateCardContent.Children.Add(rateInfo);
                ShowRate();
                rateCardContent.Children.Add(Text("新浪财经 · 在岸人民币 · 每 5 分钟查询，断网时沿用上次报价",11,dim));

                sheet.Children.Add(new Border {
                    Background=ColorOf("#0F1724"),
                    BorderBrush=ColorOf("#26354A"),
                    BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(12),
                    Padding=new Thickness(12,10,12,10),
                    Margin=new Thickness(0,0,0,9),
                    Child=rateCardContent
                });

                // 卡片 2：在线模型价目表
                var priceCardContent=new StackPanel();
                var pTop=Columns(1,0);
                Put(pTop,0,Text("在线模型价目表  ·  自动更新",13.5,soft,true));
                priceRefreshBtn=Btn("更新价目表",()=>FetchPrices(true),8);
                priceRefreshBtn.Background=ColorOf("#223045");
                priceRefreshBtn.BorderBrush=ColorOf("#364964");
                priceRefreshBtn.BorderThickness=new Thickness(1);
                priceRefreshBtn.Padding=new Thickness(12,4,12,4);
                priceRefreshBtn.FontSize=12;
                Put(pTop,1,priceRefreshBtn);
                priceCardContent.Children.Add(pTop);

                priceInfo=NumText("",12.5,mint,true);
                priceInfo.Margin=new Thickness(0,6,0,4);
                priceCardContent.Children.Add(priceInfo);
                ShowPriceStatus();
                priceCardContent.Children.Add(Text("每 24 小时自动更新并缓存在本地 · 仅下载公开报价，不上传任何日志",11,dim));

                sheet.Children.Add(new Border {
                    Background=ColorOf("#0F1724"),
                    BorderBrush=ColorOf("#26354A"),
                    BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(12),
                    Padding=new Thickness(12,10,12,10),
                    Margin=new Thickness(0,0,0,10),
                    Child=priceCardContent
                });

                // 单价表（自定义 + 在线匹配 + 内置）
                var priceTitle=Columns(1,0);
                priceTitle.Margin=new Thickness(0,0,0,6);
                Put(priceTitle,0,Text("当前生效单价",13.5,soft,true));
                Put(priceTitle,1,Text("单位：美元 / 百万 Token",11,muted));
                sheet.Children.Add(priceTitle);

                var priceRows=new StackPanel();
                Action<string,string,string,string,string,string,string,string,bool> addPriceRow=(label,badge,bBg,bFg,tip,cIn,cHit,cOut,isHeader)=>{
                    var g=Columns(2.05,.68,.68,.68);
                    g.Margin=new Thickness(12,isHeader?7:5,14,isHeader?7:5);
                    if(isHeader) {
                        Put(g,0,Text(label,11,muted,true));
                    } else {
                        var nameWrap=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                        var mTb=Text(label,11.5,soft,true);
                        mTb.MaxWidth=200;
                        if(!string.IsNullOrEmpty(tip)) mTb.ToolTip=tip;
                        nameWrap.Children.Add(mTb);
                        if(!string.IsNullOrEmpty(badge)) {
                            var p=Pill(badge,bBg,bFg,null,9.5);
                            p.Padding=new Thickness(5,1,5,1);
                            p.Margin=new Thickness(6,0,0,0);
                            if(!string.IsNullOrEmpty(tip)) p.ToolTip=tip;
                            nameWrap.Children.Add(p);
                        }
                        Put(g,0,nameWrap);
                    }
                    string[] nums={cIn,cHit,cOut};
                    for(int i=0;i<3;i++) {
                        var tb=isHeader?Text(nums[i],11,muted,true):NumText(nums[i],11.5,muted,false);
                        tb.TextAlignment=TextAlignment.Right;
                        Put(g,i+1,tb);
                    }
                    if(isHeader) {
                        priceRows.Children.Add(new Border{Background=ColorOf("#141F2F"),CornerRadius=new CornerRadius(8,8,0,0),Child=g});
                    } else {
                        priceRows.Children.Add(new Border{Height=1,Background=ColorOf("#1C283B")});
                        priceRows.Children.Add(g);
                    }
                };
                addPriceRow("模型","","","","","普通输入","缓存读取","输出",true);

                var customMap=LoadCustomPrices();
                foreach(var kv in customMap.OrderBy(x=>x.Key)) {
                    addPriceRow(kv.Key,"自定义","#1C2E3F","#78B7FF","手动自定义单价（最高优先级）",FmtRate(kv.Value[0]),FmtRate(kv.Value[1]),FmtRate(kv.Value[2]),false);
                }
                var onlineHitKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(report!=null && report.modelPricing!=null) {
                    foreach(var kv in report.modelPricing.Where(x=>x.Value!=null && x.Value.source=="online" && x.Value.rate!=null && x.Value.rate.Length==3).OrderBy(x=>x.Key)) {
                        onlineHitKeys.Add(kv.Key);
                        addPriceRow(kv.Key,"在线","#142B28",mint,"在线匹配来源："+kv.Value.matched,FmtRate(kv.Value.rate[0]),FmtRate(kv.Value.rate[1]),FmtRate(kv.Value.rate[2]),false);
                    }
                }
                Func<string[],bool> coveredByOnlineOrCustom=names=>names.Any(n=>onlineHitKeys.Contains(n) || customMap.ContainsKey(n));
                if(!customMap.ContainsKey("deepseek-flash")) {
                    addPriceRow("DeepSeek Flash","内置","#1D2636",muted,"内置规则（官方工作日峰谷 2x）","0.15","0.003","0.6",false);
                }
                if(!customMap.ContainsKey("deepseek-v4-pro")) {
                    addPriceRow("DeepSeek V4 Pro","内置","#1D2636",muted,"内置规则（官方工作日峰谷 2x）","0.66","0.022","1.98",false);
                }
                if(!coveredByOnlineOrCustom(new[]{"gpt-6.3-astra","gpt-6.2-astra"}))
                    addPriceRow("GPT-6.3 / 6.2 Astra","兜底","#1D2636",muted,"内置离线兜底（含长上下文加价）","8","0.4","40",false);
                if(!coveredByOnlineOrCustom(new[]{"gpt-6.2-sol","gpt-6.1-sol","gpt-6-sol"}))
                    addPriceRow("GPT-6.2 Sol","兜底","#1D2636",muted,"内置离线兜底","2","0.1","10",false);
                if(!coveredByOnlineOrCustom(new[]{"gemini-4-hydrogen"}))
                    addPriceRow("Gemini 4 Hydrogen","兜底","#1D2636",muted,"内置离线兜底","1.5","0.075","7.5",false);
                if(!coveredByOnlineOrCustom(new[]{"gemini-4-neon"}))
                    addPriceRow("Gemini 4 Neon","兜底","#1D2636",muted,"内置离线兜底","3","0.15","15",false);
                if(!coveredByOnlineOrCustom(new[]{"gemini-4-carbon"}))
                    addPriceRow("Gemini 4 Carbon","兜底","#1D2636",muted,"内置离线兜底","4","0.2","20",false);

                var priceSv=new ScrollViewer {
                    Content=priceRows,MaxHeight=195,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
                };
                priceRows.Margin=new Thickness(0,0,4,0);
                ApplyDarkScrollBar(priceSv);
                sheet.Children.Add(new Border {
                    Background=ColorOf("#0F1724"),
                    BorderBrush=ColorOf("#26354A"),
                    BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(12),
                    Child=priceSv
                });

                var note=Text("优先级：自定义单价 > 在线价目表（随官方调价自动更新） > 内置离线兜底；DeepSeek 保留官方工作日峰谷 2 倍规则，GPT 含长上下文加价。",11,muted);
                note.TextWrapping=TextWrapping.Wrap;
                note.LineHeight=17;
                note.Margin=new Thickness(0,10,0,0);
                sheet.Children.Add(note);
            } else {
                var help=Text("为未定价或内部代号模型设置单价（美元 / 百万 Token），优先级高于内置规则和在线价目表。",12,muted);
                help.TextWrapping=TextWrapping.Wrap;
                help.Margin=new Thickness(0,0,0,10);
                sheet.Children.Add(help);

                var customMap=LoadCustomPrices();
                var listPanel=new StackPanel();
                if(customMap.Count==0) {
                    listPanel.Children.Add(new Border {
                        Background=ColorOf("#0F1724"),BorderBrush=ColorOf("#223045"),BorderThickness=new Thickness(1),
                        CornerRadius=new CornerRadius(10),Padding=new Thickness(12),
                        Child=Text("暂未设置自定义单价，可在下方填写模型名称与单价。",12,dim)
                    });
                } else {
                    foreach(var kv in customMap.OrderBy(x=>x.Key)) {
                        string mKey=kv.Key;
                        double[] rt=kv.Value;
                        var row=Columns(1,0,0);
                        var nameTb=Text(mKey,12.5,soft,true);nameTb.ToolTip=mKey;
                        Put(row,0,nameTb);
                        var valTb=NumText(String.Format("${0} / ${1} / ${2}",FmtRate(rt[0]),FmtRate(rt[1]),FmtRate(rt[2])),11.5,mint);
                        valTb.Margin=new Thickness(10,0,10,0);
                        valTb.ToolTip="普通输入 / 缓存读取 / 输出（美元 / 百万 Token）";
                        Put(row,1,valTb);
                        var del=Tile("删除",()=>{
                            var cur=LoadCustomPrices();
                            cur.Remove(mKey);
                            if(!SaveCustomPrices(cur))return;
                            RefreshData();
                            render(true,null);
                        },false,"#2A2129","#F293AE",6);
                        del.Width=48;del.Height=25;del.FontSize=11;
                        Put(row,2,del);
                        listPanel.Children.Add(new Border {
                            Background=ColorOf("#141E2D"),BorderBrush=ColorOf("#26354B"),BorderThickness=new Thickness(1),
                            CornerRadius=new CornerRadius(9),Padding=new Thickness(10,6,8,6),Margin=new Thickness(0,0,0,6),
                            Child=row
                        });
                    }
                }
                var sv=new ScrollViewer {
                    Content=listPanel,MaxHeight=125,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                    Margin=new Thickness(0,0,-8,0)
                };
                listPanel.Margin=new Thickness(0,0,8,0);
                ApplyDarkScrollBar(sv);
                sheet.Children.Add(sv);

                sheet.Children.Add(new Border{Height=1,Background=ColorOf("#29374B"),Margin=new Thickness(0,10,0,10)});

                var modelBox=new TextBox {
                    Text=prefill ?? "",
                    Background=ColorOf("#0F1724"),Foreground=ColorOf(ink),CaretBrush=ColorOf(mint),
                    BorderBrush=ColorOf("#2A3B52"),BorderThickness=new Thickness(1),
                    Padding=new Thickness(8,5,8,5),FontSize=12.5,VerticalContentAlignment=VerticalAlignment.Center,
                    ToolTip="输入与模型明细表一致的模型名称（不区分大小写）"
                };

                // 未定价快捷填充胶囊
                if(report!=null && report.modelPricing!=null && report.rows!=null) {
                    var missingList=report.rows
                        .Where(r=>r.missing>0 && !string.Equals(r.model,"unknown",StringComparison.OrdinalIgnoreCase))
                        .GroupBy(r=>r.model,StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(g=>g.Sum(x=>x.missing))
                        .Select(g=>g.Key).Take(6).ToList();
                    if(missingList.Count>0) {
                        var chipLbl=Text("未定价快捷填充",11,muted);
                        chipLbl.Margin=new Thickness(0,0,0,6);
                        sheet.Children.Add(chipLbl);
                        var wrap=new WrapPanel{Margin=new Thickness(0,0,0,10)};
                        foreach(string mn in missingList) {
                            string targetName=mn;
                            var chip=Pill(targetName,"#2B2318","#FFBA78","#463823",10.5);
                            chip.Margin=new Thickness(0,0,6,5);
                            chip.Cursor=System.Windows.Input.Cursors.Hand;
                            chip.ToolTip="点击填入下方模型名称";
                            chip.MouseLeftButtonUp+=(s,e)=>{modelBox.Text=targetName;modelBox.Focus();modelBox.CaretIndex=modelBox.Text.Length;};
                            wrap.Children.Add(chip);
                        }
                        sheet.Children.Add(wrap);
                    }
                }

                var rName=Columns(0,1);rName.Margin=new Thickness(0,0,0,8);
                var lName=Text("模型名称",12.5,muted);lName.Width=74;Put(rName,0,lName);
                Put(rName,1,modelBox);
                sheet.Children.Add(rName);

                var rPrices=Columns(0,1,1,1);rPrices.Margin=new Thickness(0,0,0,10);
                var lPrices=Text("$/1M 单价",12.5,muted);lPrices.Width=74;lPrices.VerticalAlignment=VerticalAlignment.Bottom;lPrices.Margin=new Thickness(0,0,0,6);
                Put(rPrices,0,lPrices);
                Func<string,string,TextBox> makeNumField=(caption,hint)=>{
                    var tb=new TextBox {
                        Background=ColorOf("#0F1724"),Foreground=ColorOf(ink),CaretBrush=ColorOf(mint),
                        BorderBrush=ColorOf("#2A3B52"),BorderThickness=new Thickness(1),
                        Padding=new Thickness(8,5,8,5),FontSize=12.5,VerticalContentAlignment=VerticalAlignment.Center,
                        ToolTip=hint
                    };
                    var sp=new StackPanel{Margin=new Thickness(0,0,8,0)};
                    var cap=Text(caption,11,muted);cap.Margin=new Thickness(2,0,0,4);
                    sp.Children.Add(cap);sp.Children.Add(tb);
                    return tb;
                };
                var inBox=makeNumField("普通输入","每百万非缓存输入 Token 价格（USD）");
                var hitBox=makeNumField("缓存读取","留空默认同普通输入（USD / 1M）");
                var outBox=makeNumField("输出","每百万输出 Token 价格（USD）");
                Put(rPrices,1,(UIElement)inBox.Parent);
                Put(rPrices,2,(UIElement)hitBox.Parent);
                ((StackPanel)outBox.Parent).Margin=new Thickness(0);
                Put(rPrices,3,(UIElement)outBox.Parent);
                sheet.Children.Add(rPrices);

                if(!string.IsNullOrEmpty(prefill)) {
                    double[] existing;
                    if(customMap.TryGetValue(prefill.Trim().ToLowerInvariant(),out existing)) {
                        inBox.Text=FmtRate(existing[0]);
                        hitBox.Text=FmtRate(existing[1]);
                        outBox.Text=FmtRate(existing[2]);
                    }
                }

                var foot=Columns(1,0);
                var tipMsg=Text("保存后将立即重新计算费用",11.5,muted);
                Put(foot,0,tipMsg);
                var saveBtn=Tile("保存并重算",()=>{
                    string m=modelBox.Text.Trim().ToLowerInvariant();
                    if(m.Length==0){tipMsg.Text="请输入模型名称";tipMsg.Foreground=ColorOf("#FFBA78");modelBox.Focus();return;}
                    double inV, hitV, outV;
                    if(!double.TryParse(inBox.Text.Trim(),System.Globalization.NumberStyles.Float,inv,out inV) || inV<0 || double.IsNaN(inV) || double.IsInfinity(inV)) {
                        tipMsg.Text="请输入有效的普通输入单价";tipMsg.Foreground=ColorOf("#FFBA78");inBox.Focus();return;
                    }
                    string hitTxt=hitBox.Text.Trim();
                    if(hitTxt.Length==0) hitV=inV;
                    else if(!double.TryParse(hitTxt,System.Globalization.NumberStyles.Float,inv,out hitV) || hitV<0 || double.IsNaN(hitV) || double.IsInfinity(hitV)) {
                        tipMsg.Text="请输入有效的缓存读取单价";tipMsg.Foreground=ColorOf("#FFBA78");hitBox.Focus();return;
                    }
                    if(!double.TryParse(outBox.Text.Trim(),System.Globalization.NumberStyles.Float,inv,out outV) || outV<0 || double.IsNaN(outV) || double.IsInfinity(outV)) {
                        tipMsg.Text="请输入有效的输出单价";tipMsg.Foreground=ColorOf("#FFBA78");outBox.Focus();return;
                    }
                    var cur=LoadCustomPrices();
                    cur[m]=new[]{Math.Round(inV,6),Math.Round(hitV,6),Math.Round(outV,6)};
                    if(!SaveCustomPrices(cur))return;
                    RefreshData();
                    render(true,null);
                },true,"Transparent",bg,8);
                saveBtn.Width=96;saveBtn.Height=34;
                Put(foot,1,saveBtn);
                sheet.Children.Add(foot);
            }
            cancel.Focus();
        };
        render(startCustomTab,prefillModel);
    }
    Dictionary<string,string> LoadPathOverrides() {
        var map=new Dictionary<string,string>();
        try {
            if(File.Exists(pathsFile)) {
                var raw=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(pathsFile,Encoding.UTF8));
                if(raw!=null) {
                    foreach(var p in builtinPlatforms) {
                        string v;
                        if(raw.TryGetValue(p.key,out v) && !string.IsNullOrWhiteSpace(v)) map[p.key]=v.Trim();
                    }
                }
            }
        } catch {}
        return map;
    }
    void SavePathOverrides(Dictionary<string,string> map) {
        var clean=new Dictionary<string,string>();
        foreach(var p in builtinPlatforms) {
            string v;
            if(map.TryGetValue(p.key,out v) && !string.IsNullOrWhiteSpace(v)) clean[p.key]=v.Trim();
        }
        try {
            if(clean.Count==0) {
                if(File.Exists(pathsFile)) File.Delete(pathsFile);
            } else {
                Directory.CreateDirectory(dataDir);
                string json=new JavaScriptSerializer().Serialize(clean);
                File.WriteAllText(pathsFile,json,new UTF8Encoding(false));
            }
        } catch(Exception e) {
            MessageBox.Show("无法保存数据目录设置："+e.Message);
            return;
        }
        ClosePicker();
        RefreshData();
    }
    void EditPaths() { EditPaths(false); }
    void EditPaths(bool startCustomTab) {
        OpenModal(580);
        Action<bool> render=null;
        render=(customTab)=>{
            sheet.Children.Clear();
            var title=Columns(1,0);
            Put(title,0,Text("数据目录与扩展",18,soft,true));
            var cancel=Tile("×",ClosePicker,false,"Transparent",muted,8);
            cancel.Width=30;cancel.Height=30;cancel.FontSize=18;
            Put(title,1,cancel);
            sheet.Children.Add(title);

            var tabGrid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            var bBuiltin=Tile("内置目录",()=>{if(customTab)render(false);},!customTab,"Transparent",!customTab?bg:muted,7);
            bBuiltin.Margin=new Thickness(2);bBuiltin.Height=29;
            var bCustom=Tile("自定义平台",()=>{if(!customTab)render(true);},customTab,"Transparent",customTab?bg:muted,7);
            bCustom.Margin=new Thickness(2);bCustom.Height=29;
            tabGrid.Children.Add(bBuiltin);tabGrid.Children.Add(bCustom);
            sheet.Children.Add(new Border {
                Background=ColorOf("#0D141F"),BorderBrush=ColorOf("#243247"),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(10),Padding=new Thickness(3),Margin=new Thickness(0,12,0,12),Child=tabGrid
            });

            if(!customTab) {
                var cur=LoadPathOverrides();
                var help=Text("留空则自动探测默认位置；若日志存放在自定义路径，可在此指定。",12,muted);
                help.Margin=new Thickness(0,0,0,12);
                sheet.Children.Add(help);

                var listPanel=new StackPanel();
                var boxes=new TextBox[builtinPlatforms.Length];
                for(int i=0;i<builtinPlatforms.Length;i++) {
                    int idx=i;
                    var bp=builtinPlatforms[i];
                    var row=Columns(0,1,0);
                    row.Margin=new Thickness(0,0,0,8);
                    var lblWrap=new StackPanel{Orientation=Orientation.Horizontal,Width=142,VerticalAlignment=VerticalAlignment.Center};
                    var dot=Dot(bp.accent,7);dot.Margin=new Thickness(0,0,8,0);
                    lblWrap.Children.Add(dot);
                    lblWrap.Children.Add(Text(bp.name,12.5,soft,true));
                    Put(row,0,lblWrap);

                    string existing;
                    cur.TryGetValue(bp.key,out existing);
                    var tb=new TextBox {
                        Text=existing ?? "",
                        Background=ColorOf("#0F1724"),Foreground=ColorOf(ink),CaretBrush=ColorOf(mint),
                        BorderBrush=ColorOf("#2A3B52"),BorderThickness=new Thickness(1),
                        Padding=new Thickness(8,5,8,5),FontSize=12,
                        VerticalContentAlignment=VerticalAlignment.Center,
                        ToolTip="默认位置："+bp.hint
                    };
                    boxes[i]=tb;
                    Put(row,1,tb);

                    var browse=Tile("浏览",()=>{
                        using(var dlg=new Forms.FolderBrowserDialog {Description="选择 "+bp.name+" 日志目录",ShowNewFolderButton=false}) {
                            if(Directory.Exists(boxes[idx].Text.Trim())) dlg.SelectedPath=boxes[idx].Text.Trim();
                            if(dlg.ShowDialog()==Forms.DialogResult.OK) boxes[idx].Text=dlg.SelectedPath;
                        }
                    },false,"#223045",soft,7);
                    browse.Width=54;browse.Height=30;browse.Margin=new Thickness(8,0,0,0);browse.FontSize=12;
                    Put(row,2,browse);
                    listPanel.Children.Add(row);
                }
                var sv=new ScrollViewer {Content=listPanel,MaxHeight=255,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(0,0,-8,0)};
                listPanel.Margin=new Thickness(0,0,8,0);
                ApplyDarkScrollBar(sv);
                sheet.Children.Add(sv);

                sheet.Children.Add(new Border{Height=1,Background=ColorOf("#29374B"),Margin=new Thickness(0,10,0,12)});
                var foot=Columns(1,0,0);
                Put(foot,0,Text("修改后将立即重新扫描本地日志",11.5,muted));
                var resetBtn=Tile("恢复默认",()=>{foreach(var tb in boxes) tb.Text="";},false,"Transparent",mint,8);
                resetBtn.Width=78;resetBtn.Height=34;resetBtn.Margin=new Thickness(0,0,8,0);
                Put(foot,1,resetBtn);
                var saveBtn=Tile("保存并刷新",()=>{
                    var next=new Dictionary<string,string>();
                    for(int i=0;i<builtinPlatforms.Length;i++) {
                        string val=boxes[i].Text.Trim();
                        if(val.Length>0) next[builtinPlatforms[i].key]=val;
                    }
                    SavePathOverrides(next);
                },true,"Transparent",bg,8);
                saveBtn.Width=96;saveBtn.Height=34;
                Put(foot,2,saveBtn);
                sheet.Children.Add(foot);
            } else {
                var help=Text("支持自动嗅探 OpenAI / Anthropic / 通用 JSONL 与 JSON 日志中的 Token 用量。",12,muted);
                help.Margin=new Thickness(0,0,0,10);
                sheet.Children.Add(help);

                var existingPanel=new StackPanel();
                if(customItems.Count==0) {
                    var emptyBox=new Border {
                        Background=ColorOf("#0F1724"),BorderBrush=ColorOf("#223045"),BorderThickness=new Thickness(1),
                        CornerRadius=new CornerRadius(10),Padding=new Thickness(12),
                        Child=Text("暂未添加自定义平台，可在下方填写名称和日志目录添加。",12,dim)
                    };
                    existingPanel.Children.Add(emptyBox);
                } else {
                    foreach(var item in customItems) {
                        var cp=item;
                        var cardRow=Columns(0,0,1,0);
                        var d=Dot(cp.accent,8);d.Margin=new Thickness(0,0,8,0);
                        Put(cardRow,0,d);
                        var nTb=Text(cp.name,13,soft,true);nTb.Margin=new Thickness(0,0,10,0);
                        Put(cardRow,1,nTb);
                        var pTb=Text(cp.path,11.5,muted);pTb.ToolTip=cp.path;
                        Put(cardRow,2,pTb);
                        var del=Tile("删除",()=>{
                            var list=LoadCustomPlatforms().Where(x=>x.key!=cp.key).ToList();
                            if(!SaveCustomPlatforms(list))return;
                            visible.Remove(cp.key);
                            if(filterKey==cp.key) filterKey=null;
                            if(hasSavedPlatforms) PersistVisible(visible);
                            RefreshData();
                            render(true);
                        },false,"#2A2129","#F293AE",6);
                        del.Width=50;del.Height=26;del.FontSize=11.5;del.Margin=new Thickness(8,0,0,0);
                        Put(cardRow,3,del);
                        existingPanel.Children.Add(new Border {
                            Background=ColorOf("#141E2D"),BorderBrush=ColorOf("#26354B"),BorderThickness=new Thickness(1),
                            CornerRadius=new CornerRadius(9),Padding=new Thickness(10,6,8,6),Margin=new Thickness(0,0,0,6),
                            Child=cardRow
                        });
                    }
                }
                var sv=new ScrollViewer {Content=existingPanel,MaxHeight=130,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(0,0,-8,0)};
                existingPanel.Margin=new Thickness(0,0,8,0);
                ApplyDarkScrollBar(sv);
                sheet.Children.Add(sv);

                sheet.Children.Add(new Border{Height=1,Background=ColorOf("#29374B"),Margin=new Thickness(0,10,0,10)});
                var addHeader=Text("添加新平台",13.5,soft,true);
                addHeader.Margin=new Thickness(0,0,0,10);
                sheet.Children.Add(addHeader);

                string chosenColor=customPalette[customItems.Count%customPalette.Length];
                var r1=Columns(0,1,0);r1.Margin=new Thickness(0,0,0,8);
                var lbl1=Text("平台名称",12.5,muted);lbl1.Width=74;Put(r1,0,lbl1);
                var nameBox=new TextBox {
                    Background=ColorOf("#0F1724"),Foreground=ColorOf(ink),CaretBrush=ColorOf(mint),
                    BorderBrush=ColorOf("#2A3B52"),BorderThickness=new Thickness(1),
                    Padding=new Thickness(8,5,8,5),FontSize=12.5,VerticalContentAlignment=VerticalAlignment.Center,
                    ToolTip="例如：OpenHands、Cursor Agent、Windsurf"
                };
                Put(r1,1,nameBox);
                var colorBar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center};
                var colorBtns=new Border[customPalette.Length];
                Action refreshColors=()=>{
                    for(int c=0;c<customPalette.Length;c++) {
                        bool sel=customPalette[c]==chosenColor;
                        colorBtns[c].BorderBrush=ColorOf(sel?"#F2F5F9":"Transparent");
                        colorBtns[c].BorderThickness=new Thickness(sel?2:0);
                    }
                };
                for(int c=0;c<customPalette.Length;c++) {
                    string hex=customPalette[c];
                    var cb=new Border {
                        Width=16,Height=16,CornerRadius=new CornerRadius(8),Background=ColorOf(hex),
                        Margin=new Thickness(2,0,2,0),Cursor=System.Windows.Input.Cursors.Hand
                    };
                    cb.MouseLeftButtonUp+=(s,e)=>{chosenColor=hex;refreshColors();};
                    colorBtns[c]=cb;colorBar.Children.Add(cb);
                }
                refreshColors();
                Put(r1,2,colorBar);
                sheet.Children.Add(r1);

                var r2=Columns(0,1,0);r2.Margin=new Thickness(0,0,0,10);
                var lbl2=Text("日志目录",12.5,muted);lbl2.Width=74;Put(r2,0,lbl2);
                var pathBox=new TextBox {
                    Background=ColorOf("#0F1724"),Foreground=ColorOf(ink),CaretBrush=ColorOf(mint),
                    BorderBrush=ColorOf("#2A3B52"),BorderThickness=new Thickness(1),
                    Padding=new Thickness(8,5,8,5),FontSize=12,VerticalContentAlignment=VerticalAlignment.Center,
                    ToolTip="选择存放 .jsonl / .json 会话日志的文件夹"
                };
                Put(r2,1,pathBox);
                var brBtn=Tile("浏览",()=>{
                    using(var dlg=new Forms.FolderBrowserDialog {Description="选择自定义 AI 工具的日志目录",ShowNewFolderButton=false}) {
                        if(Directory.Exists(pathBox.Text.Trim())) dlg.SelectedPath=pathBox.Text.Trim();
                        if(dlg.ShowDialog()==Forms.DialogResult.OK) pathBox.Text=dlg.SelectedPath;
                    }
                },false,"#223045",soft,7);
                brBtn.Width=54;brBtn.Height=30;brBtn.Margin=new Thickness(8,0,0,0);brBtn.FontSize=12;
                Put(r2,2,brBtn);
                sheet.Children.Add(r2);

                var foot=Columns(1,0);
                var tipMsg=Text("添加后自动开启显示并立即扫描",11.5,muted);
                Put(foot,0,tipMsg);
                var addBtn=Tile("添加并扫描",()=>{
                    string n=nameBox.Text.Trim(), p=pathBox.Text.Trim();
                    if(n.Length==0){tipMsg.Text="请输入平台名称";tipMsg.Foreground=ColorOf("#FFBA78");nameBox.Focus();return;}
                    if(p.Length==0 || !Directory.Exists(p)){tipMsg.Text="请选择存在的日志目录";tipMsg.Foreground=ColorOf("#FFBA78");pathBox.Focus();return;}
                    var list=LoadCustomPlatforms();
                    int maxNum=0;
                    foreach(var it in list) {
                        int parsed;
                        if(it.key.StartsWith("X") && int.TryParse(it.key.Substring(1),out parsed) && parsed>maxNum) maxNum=parsed;
                    }
                    string newKey="X"+(maxNum+1);
                    list.Add(new CustomPlatformItem {key=newKey,name=n,accent=chosenColor,path=p});
                    if(!SaveCustomPlatforms(list))return;
                    visible.Add(newKey);
                    if(hasSavedPlatforms) PersistVisible(visible);
                    ClosePicker();
                    RefreshData();
                },true,"Transparent",bg,8);
                addBtn.Width=96;addBtn.Height=34;
                Put(foot,1,addBtn);
                sheet.Children.Add(foot);
            }
            cancel.Focus();
        };
        render(startCustomTab);
    }
    static string FindNode() {
        string baseDir=AppDomain.CurrentDomain.BaseDirectory;
        var candidates=new List<string> {
            Path.Combine(baseDir,@"程序文件\node.exe"),
            Path.Combine(baseDir,"node.exe")
        };
        string pathEnv=Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach(string dir in pathEnv.Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries)) {
            string d=dir.Trim().Trim('"');
            if(d.Length>0) candidates.Add(Path.Combine(d,"node.exe"));
        }
        string pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if(!string.IsNullOrEmpty(pf)) candidates.Add(Path.Combine(pf,@"nodejs\node.exe"));
        if(!string.IsNullOrEmpty(pf86)) candidates.Add(Path.Combine(pf86,@"nodejs\node.exe"));
        if(!string.IsNullOrEmpty(local)) candidates.Add(Path.Combine(local,@"Programs\nodejs\node.exe"));
        string nvm=Environment.GetEnvironmentVariable("NVM_SYMLINK");
        if(!string.IsNullOrEmpty(nvm)) candidates.Add(Path.Combine(nvm,"node.exe"));
        if(!string.IsNullOrEmpty(home)) {
            candidates.Add(Path.Combine(home,@"scoop\shims\node.exe"));
            candidates.Add(Path.Combine(home,@".volta\bin\node.exe"));
        }
        foreach(string p in candidates) {
            try {if(File.Exists(p))return p;} catch {}
        }
        return null;
    }
    void StopWorker() {
        if(worker==null)return;
        try {worker.StandardInput.Close();}catch{}
        worker.Dispose();worker=null;
    }
    void RefreshData() {
        FetchRate(false);
        FetchPrices(false);
        if(busy && DateTime.UtcNow-started<TimeSpan.FromSeconds(90))return;
        try {
            if(busy || worker==null || worker.HasExited) {
                StopWorker();
                string nodeExe=FindNode();
                if(nodeExe==null) {
                    busy=false;
                    SetSyncState(2,"未检测到 Node.js 环境\n请安装 Node.js 24+，或在「程序文件」目录放入便携版 node.exe");
                    return;
                }
                var info=new ProcessStartInfo(nodeExe,"\""+Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"程序文件\meter.cjs")+"\"") {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                    StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true};
                info.EnvironmentVariables.Remove("NODE_OPTIONS");
                info.EnvironmentVariables["TOKENFLOW_CONFIG"]=pathsFile;
                info.EnvironmentVariables["TOKENFLOW_CUSTOM"]=customPlatformsFile;
                info.EnvironmentVariables["TOKENFLOW_ONLINE_PRICES"]=onlinePricesFile;
                info.EnvironmentVariables["TOKENFLOW_CUSTOM_PRICES"]=customPricesFile;
                var proc=Process.Start(info);
                worker=proc;
                proc.OutputDataReceived+=(s,e)=>{
                    if(e.Data==null)return;
                    Report data=null;
                    try {data=new JavaScriptSerializer {MaxJsonLength=64000000}.Deserialize<Report>(e.Data);}catch{}
                    Dispatcher.BeginInvoke(new Action(()=>{
                        if(worker!=proc || quit)return;
                        busy=false;
                        if(data==null){
                            SetSyncState(2,"读取失败，请检查日志权限后刷新");
                            return;
                        }
                        if(!hasSavedPlatforms && data.files!=null) {
                            var detected=new HashSet<string>(allPlatforms.Where(p=>data.files.ContainsKey(p.key) && data.files[p.key]>0).Select(p=>p.key));
                            if(detected.Count>0) visible=detected;
                            hasSavedPlatforms=true;
                        }
                        report=data;
                        lastUpdate=Now;
                        DisplayReport();
                        if(rescanAfterBusy) {
                            rescanAfterBusy=false;
                            RefreshData();
                        }
                    }));
                };
                proc.BeginOutputReadLine();proc.BeginErrorReadLine();
            }
            started=DateTime.UtcNow;busy=true;
            if(report==null) SetSyncState(0,"正在扫描本地日志…");
            worker.StandardInput.WriteLine("scan");worker.StandardInput.Flush();
        } catch(Exception err) {
            busy=false;
            SetSyncState(2,"读取失败  ·  "+err.Message);
        }
    }

    string filterKey=null;
    static string Price(Totals t,Func<double,string> money) {
        if(t.total==0)return "—";
        return t.missing==t.total?"未定价":money(t.cost)+(t.missing>0?" *":"");
    }
    object PlatformTooltip(PlatformDef p,Totals t,double share,bool counted) {
        var tip=new StackPanel{MinWidth=190};
        var head=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,6)};
        var dot=Dot(p.accent,8);dot.Margin=new Thickness(0,0,7,0);
        head.Children.Add(dot);
        head.Children.Add(Text(p.name,13,soft,true));
        tip.Children.Add(head);
        Action<string,string> row=(k,v)=>{
            var g=Columns(1,0);g.Margin=new Thickness(0,2,0,2);
            Put(g,0,Text(k,11.5,muted));
            var val=NumText(v,11.5,ink,true);val.Margin=new Thickness(16,0,0,0);
            Put(g,1,val);
            tip.Children.Add(g);
        };
        row("扫描日志",FileCount(p.key)+" 份");
        if(counted) {
            row("非缓存输入",N(t.raw));
            row("缓存读取",N(t.hit));
            row("输出 Token",N(t.output));
            if(t.missing>0)row("未定价",N(t.missing));
            if(share>0)row("当前占比",share.ToString("P1"));
        } else if(t.calls>0) {
            row("响应次数",N(t.calls)+" 次");
        }
        var hint=Text(filterKey==p.key?"点击恢复已选平台":"点击单独筛选此平台",11,mint);
        hint.Margin=new Thickness(0,6,0,0);
        tip.Children.Add(hint);
        return tip;
    }
    Border Platform(PlatformDef p,Totals t,long grandTotal,bool onlyCalls) {
        string label=p.name, accent=p.accent;
        bool counted=t.total>0;
        bool noUsage=!counted && t.calls>0;
        bool selected=filterKey==p.key;
        double share=grandTotal>0?(onlyCalls?(double)t.calls/grandTotal:(double)t.total/grandTotal):0;

        var body=new StackPanel();
        var title=Columns(0,1,0);
        var dot=Dot(accent,8);dot.Margin=new Thickness(0,0,8,0);
        Put(title,0,dot);
        Put(title,1,Text(label,13.5,soft,true));
        if(counted && t.missing==t.total) {
            Put(title,2,Pill("未定价","#2E271A","#FFBA78","#4B3D24",10.5));
        } else {
            Put(title,2,NumText(Price(t,Money),13,counted?ink:dim,true));
        }
        body.Children.Add(title);

        string amount=counted?N(t.total):noUsage?N(t.calls)+" 次":"暂无记录";
        var number=NumText(amount,22,counted||noUsage?ink:dim,true);
        number.Margin=new Thickness(0,8,0,6);
        body.Children.Add(number);

        if(counted) {
            var sub=Columns(1,0);
            var hitWrap=new StackPanel{Orientation=Orientation.Horizontal};
            hitWrap.Children.Add(Text("命中 ",11,muted));
            hitWrap.Children.Add(NumText(t.Rate,11,t.HitRatio>=0.7?mint:ink,true));
            var outWrap=new StackPanel{Orientation=Orientation.Horizontal};
            outWrap.Children.Add(Text("输出 ",11,muted));
            outWrap.Children.Add(NumText(N(t.output),11,ink));
            Put(sub,0,hitWrap);Put(sub,1,outWrap);
            body.Children.Add(sub);
        } else {
            body.Children.Add(Text(noUsage?"日志未提供有效 Token 数":"所选时段无用量数据",11,dim));
        }

        var foot=Columns(1,0);
        foot.Margin=new Thickness(0,10,0,0);
        var track=new Grid{Height=3,VerticalAlignment=VerticalAlignment.Center};
        track.Children.Add(new Border{Background=ColorOf("#202C3E"),CornerRadius=new CornerRadius(2)});
        double fillRatio=share>0?Math.Max(0.02,Math.Min(1.0,share)):0;
        if(fillRatio>0) {
            var barGrid=Columns(fillRatio,Math.Max(0,1-fillRatio));
            var bar=new Border{Background=ColorOf(accent),CornerRadius=new CornerRadius(2)};
            Put(barGrid,0,bar);
            track.Children.Add(barGrid);
        }
        Put(foot,0,track);
        var shareLabel=NumText(share>0?share.ToString("P1"):"—",10.5,share>0?muted:dim);
        shareLabel.Margin=new Thickness(10,0,0,0);
        Put(foot,1,shareLabel);
        body.Children.Add(foot);

        var frame=new Border {
            Background=selected?Grad("#203347","#172536"):Grad("#182232","#121A27"),
            BorderBrush=selected?ColorOf(accent):Grad("#33445E","#1E2A3C"),
            BorderThickness=new Thickness(selected?1.5:1),
            CornerRadius=new CornerRadius(14),
            Padding=new Thickness(15,13,15,13),
            Margin=new Thickness(5),
            Cursor=System.Windows.Input.Cursors.Hand,
            Child=body
        };
        frame.ToolTip=PlatformTooltip(p,t,share,counted);
        ToolTipService.SetInitialShowDelay(frame,180);
        frame.MouseLeftButtonUp+=(s,e)=>{filterKey=filterKey==p.key?null:p.key;DisplayReport();};
        frame.MouseEnter+=(s,e)=>{frame.BorderBrush=ColorOf(accent);if(!selected)frame.Background=Grad("#1D2A3D","#151F2E");};
        frame.MouseLeave+=(s,e)=>{
            frame.BorderBrush=selected?ColorOf(accent):Grad("#33445E","#1E2A3C");
            if(!selected)frame.Background=Grad("#182232","#121A27");
        };
        return frame;
    }
    bool OnlyQoder() {return filterKey=="Q" || (filterKey==null && visible.SetEquals(new[]{"Q"}));}
    object ChartTooltip(string title,double[] vals,double total,bool responses,bool money) {
        var tip=new StackPanel{MinWidth=170};
        var head=Text(title,12.5,soft,true);head.Margin=new Thickness(0,0,0,6);
        tip.Children.Add(head);
        Func<double,string> fmt=x=>money?Money(x):N((long)x)+(responses?" 次":"");
        for(int k=0;k<allPlatforms.Count;k++) {
            if(vals[k]<=0)continue;
            var p=allPlatforms[k];
            var g=Columns(0,1,0);g.Margin=new Thickness(0,2,0,2);
            var dot=Dot(p.accent,7);dot.Margin=new Thickness(0,0,7,0);
            Put(g,0,dot);
            Put(g,1,Text(p.name,11.5,muted));
            var v=NumText(fmt(vals[k]),11.5,ink,true);v.Margin=new Thickness(16,0,0,0);
            Put(g,2,v);
            tip.Children.Add(g);
        }
        tip.Children.Add(new Border{Height=1,Background=ColorOf("#2A394E"),Margin=new Thickness(0,6,0,5)});
        var sumRow=Columns(1,0);
        Put(sumRow,0,Text("合计",12,muted,true));
        var sumVal=NumText(fmt(total),12,mint,true);sumVal.Margin=new Thickness(16,0,0,0);
        Put(sumRow,1,sumVal);
        tip.Children.Add(sumRow);
        return tip;
    }
    static void ComputeHeatThresholds(List<double> positives,out double t1,out double t2,out double t3) {
        t1=t2=t3=0;
        if(positives.Count==0)return;
        positives.Sort();
        double maxPos=positives[positives.Count-1];
        if(positives.Count>=4) {
            t1=positives[(int)((positives.Count-1)*0.25)];
            t2=positives[(int)((positives.Count-1)*0.50)];
            t3=positives[(int)((positives.Count-1)*0.75)];
        }
        if(t1<=0 || t1>=t3) {
            t1=maxPos*0.25;t2=maxPos*0.50;t3=maxPos*0.75;
        }
    }
    Border Chart(List<Row> rows,List<Row> allIncluded,DateTime from,DateTime today) {
        var box=new StackPanel();
        var top=Columns(0,0,1,0,0);
        int pCount=allPlatforms.Count;
        bool monthly=scope==4 && selectedMode==2;
        bool hourly=scope==0 || (scope==4 && !monthly && (selectedMode==0 || (selectedMode==3 && from==today)));
        int days=(today-from).Days+1;
        int span=Math.Max(1,(int)Math.Ceiling(days/40.0));
        int count=monthly?today.Month:(hourly?24:(days+span-1)/span);
        bool responses=OnlyQoder() && !rows.Any(r=>r.total>0) && (!chartHeatmap || !allIncluded.Any(r=>r.total>0));
        bool money=chartMoney && !responses;

        bool isDayHeat=hourly;
        bool isWeekHeat=!monthly && !isDayHeat && days>=2 && days<=7;
        bool isMonthHeat=scope==2 || (scope==4 && selectedMode==1) || (!monthly && !isDayHeat && !isWeekHeat && days>=8 && days<=45);
        DateTime heatEnd=(scope==4 && selectedMode==2)?today:Now.Date;
        string heatSpanLabel=isDayHeat?(from==Now.Date?"今日":from.ToString("MM/dd"))+" · 每格 6 分钟":
            isWeekHeat?(scope==1?"本周":days+" 天")+" · 每格 1 小时":
            isMonthHeat?((scope==2 || (scope==4 && selectedMode==1))?from.ToString("M 月"):days+" 天")+" · 每格 3 小时":
            ((scope==4 && selectedMode==2)?heatEnd.ToString("yyyy 年"):"近一年");

        var data=new double[count,pCount];
        foreach(var r in rows) {
            int pIdx=IndexOfPlatform(r.platform);
            if(pIdx<0)continue;
            var time=DateTime.ParseExact(r.hour,"yyyy-MM-dd'T'HH",System.Globalization.CultureInfo.InvariantCulture);
            int i=monthly?time.Month-1:hourly?time.Hour:(time.Date-from).Days/span;
            if(i>=0 && i<count) data[i,pIdx]+=responses?r.calls:money?r.cost:r.total;
        }
        Func<int,double> sumAt=i=>Enumerable.Range(0,pCount).Sum(k=>data[i,k]);
        double peak=Enumerable.Range(0,count).Max(sumAt);

        string chartTitle=chartHeatmap?"活跃热力图":(monthly?"每月趋势":hourly?"每小时用量":(span==1?"每日趋势":"用量趋势"));
        Put(top,0,Text(chartTitle,15.5,soft,true));

        var badges=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0)};
        if(chartHeatmap) {
            badges.Children.Add(Pill(heatSpanLabel,"#121C2A",muted,"#26364D",11));
        } else {
            if(span>1 && !monthly && !hourly) {
                var spanBadge=Pill("每柱 "+span+" 天","#121C2A",muted,"#26364D",11);
                spanBadge.Margin=new Thickness(0,0,6,0);
                badges.Children.Add(spanBadge);
            }
            badges.Children.Add(Pill("峰值 "+(money?Money(peak):Compact(peak,false,"")+(responses?" 次":" Token")),"#121C2A",muted,"#26364D",11));
        }
        Put(top,1,badges);

        var legend=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,14,0)};
        if(!chartHeatmap) {
            for(int k=0;k<pCount;k++) {
                var p=allPlatforms[k];
                if(!visible.Contains(p.key) || (filterKey!=null && filterKey!=p.key))continue;
                if(!responses && !rows.Any(r=>r.platform==p.key && r.total>0))continue;
                var item=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(10,0,0,0)};
                var dot=Dot(p.accent,7);dot.Margin=new Thickness(0,0,5,0);
                item.Children.Add(dot);
                item.Children.Add(Text(p.name,11,muted));
                legend.Children.Add(item);
            }
        }
        Put(top,2,legend);

        Func<string,bool,Action,Button> segBtn=(lbl,active,act)=>{
            var b=Tile(lbl,act,false,active?"#273951":"Transparent",active?soft:muted,6);
            b.Height=26;b.Padding=new Thickness(11,0,11,0);b.FontSize=11.5;
            b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            if(active){b.BorderBrush=ColorOf("#3D5473");b.BorderThickness=new Thickness(1);}
            System.Windows.Automation.AutomationProperties.SetName(b,lbl);
            return b;
        };

        var modeGrid=new StackPanel{Orientation=Orientation.Horizontal};
        modeGrid.Children.Add(segBtn("柱状图",!chartHeatmap,()=>{if(chartHeatmap){chartHeatmap=false;DisplayReport();}}));
        modeGrid.Children.Add(segBtn("热力图",chartHeatmap,()=>{if(!chartHeatmap){chartHeatmap=true;DisplayReport();}}));
        var modeSeg=new Border {
            Background=ColorOf("#0D141F"),
            BorderBrush=ColorOf("#243247"),
            BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),
            Padding=new Thickness(2),
            Margin=new Thickness(0,0,8,0),
            Child=modeGrid
        };
        Put(top,3,modeSeg);

        if(responses) {
            Put(top,4,Pill("模型响应次数","#121C2A",muted,"#26364D",11));
        } else {
            var segGrid=new StackPanel{Orientation=Orientation.Horizontal};
            segGrid.Children.Add(segBtn("Token",!money,()=>{if(chartMoney){chartMoney=false;DisplayReport();}}));
            segGrid.Children.Add(segBtn("费用",money,()=>{if(!chartMoney){chartMoney=true;DisplayReport();}}));
            var seg=new Border {
                Background=ColorOf("#0D141F"),
                BorderBrush=ColorOf("#243247"),
                BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(8),
                Padding=new Thickness(2),
                Child=segGrid
            };
            Put(top,4,seg);
        }
        box.Children.Add(top);

        if(chartHeatmap) {
            string[] heatColors={"#151E2C","#113D36","#1C6B5B","#32A88E","#59E1C0"};
            string[] weekNames={"周日","周一","周二","周三","周四","周五","周六"};
            var heatSource=(filterKey!=null)?allIncluded.Where(r=>r.platform==filterKey):allIncluded;
            Canvas canvas=null;
            string footSummary="";
            double t1,t2,t3;

            if(isDayHeat) {
                string targetDay=from.ToString("yyyy-MM-dd");
                var slotMap=new double[240,pCount];
                if(report.slices!=null) {
                    foreach(var sl in report.slices) {
                        if(sl.day!=targetDay || !visible.Contains(sl.platform) || (filterKey!=null && sl.platform!=filterKey))continue;
                        if(sl.slot<0 || sl.slot>=240)continue;
                        int pIdx=IndexOfPlatform(sl.platform);
                        if(pIdx>=0) slotMap[sl.slot,pIdx]+=responses?sl.calls:money?sl.cost:sl.total;
                    }
                }
                var positives=new List<double>();
                int activeSlots=0;
                double heatTotal=0;
                for(int sl=0;sl<240;sl++) {
                    double s=0;
                    for(int k=0;k<pCount;k++) s+=slotMap[sl,k];
                    if(s>0){positives.Add(s);activeSlots++;heatTotal+=s;}
                }
                ComputeHeatThresholds(positives,out t1,out t2,out t3);

                const double cellW=28,cellH=11,stepX=32,stepY=14,leftW=42,topH=18;
                canvas=new Canvas{Width=leftW+24*stepX-4,Height=topH+10*stepY-3};
                for(int h=0;h<24;h+=2) {
                    var hl=NumText(h.ToString("00")+"时",10.5,muted);
                    Canvas.SetLeft(hl,leftW+h*stepX);Canvas.SetTop(hl,0);
                    canvas.Children.Add(hl);
                }
                int[] minTicks={0,3,6,9};
                foreach(int r in minTicks) {
                    var ml=NumText((r*6).ToString("00")+"分",10,muted);
                    Canvas.SetLeft(ml,0);Canvas.SetTop(ml,topH+r*stepY-2);
                    canvas.Children.Add(ml);
                }
                var nowTime=Now;
                bool isToday=(from==nowTime.Date);
                for(int col=0;col<24;col++) {
                    for(int row=0;row<10;row++) {
                        int slot=col*10+row;
                        var arr=new double[pCount];
                        double val=0;
                        for(int k=0;k<pCount;k++){arr[k]=slotMap[slot,k];val+=arr[k];}
                        int lvl=val<=0?0:val<=t1?1:val<=t2?2:val<=t3?3:4;
                        bool isFuture=isToday && (col>nowTime.Hour || (col==nowTime.Hour && row*6>nowTime.Minute));
                        var normalBorder=ColorOf(lvl==0?"#1E2A3C":heatColors[lvl]);
                        var sq=new Border {
                            Width=cellW,Height=cellH,
                            CornerRadius=new CornerRadius(2.5),
                            Background=ColorOf(heatColors[lvl]),
                            BorderBrush=normalBorder,
                            BorderThickness=new Thickness(1),
                            Opacity=isFuture?0.3:1.0
                        };
                        string slotTitle=String.Format("{0:yyyy/MM/dd}  {1:00}:{2:00} – {1:00}:{3:00}",from,col,row*6,row*6+5);
                        if(val>0) sq.ToolTip=ChartTooltip(slotTitle,arr,val,responses,money);
                        else sq.ToolTip=Text(slotTitle+(isFuture?"\n尚未到达":"\n该时段暂无用量"),11.5,muted);
                        ToolTipService.SetInitialShowDelay(sq,60);
                        sq.MouseEnter+=(s,e)=>{sq.BorderBrush=ColorOf("#8CF0D8");sq.BorderThickness=new Thickness(1.2);};
                        sq.MouseLeave+=(s,e)=>{sq.BorderBrush=normalBorder;sq.BorderThickness=new Thickness(1);};
                        Canvas.SetLeft(sq,leftW+col*stepX);
                        Canvas.SetTop(sq,topH+row*stepY);
                        canvas.Children.Add(sq);
                    }
                }
                string totalStr=money?Money(heatTotal):Compact(heatTotal,false,"")+(responses?" 次":" Token");
                footSummary=String.Format("{0}活跃 {1} 个时段（每 6 分钟）  ·  累计 {2}",from==Now.Date?"今日":from.ToString("MM/dd "),activeSlots,totalStr);
            } else if(isWeekHeat) {
                DateTime wStart=from;
                int rowCount=(scope==1)?7:days;
                var hourMap=new double[rowCount,24,pCount];
                foreach(var r in heatSource) {
                    int pIdx=IndexOfPlatform(r.platform);
                    if(pIdx<0)continue;
                    var t=DateTime.ParseExact(r.hour,"yyyy-MM-dd'T'HH",System.Globalization.CultureInfo.InvariantCulture);
                    int rIdx=(t.Date-wStart).Days;
                    if(rIdx>=0 && rIdx<rowCount && t.Hour>=0 && t.Hour<24) {
                        hourMap[rIdx,t.Hour,pIdx]+=responses?r.calls:money?r.cost:r.total;
                    }
                }
                var positives=new List<double>();
                int activeHours=0;
                double heatTotal=0;
                for(int r=0;r<rowCount;r++) {
                    for(int h=0;h<24;h++) {
                        double s=0;
                        for(int k=0;k<pCount;k++) s+=hourMap[r,h,k];
                        if(s>0){positives.Add(s);activeHours++;heatTotal+=s;}
                    }
                }
                ComputeHeatThresholds(positives,out t1,out t2,out t3);

                const double cellW=27,cellH=14,stepX=31,stepY=18,leftW=68,topH=18;
                canvas=new Canvas{Width=leftW+24*stepX-4,Height=topH+rowCount*stepY-4};
                for(int h=0;h<24;h+=2) {
                    var hl=NumText(h.ToString("00")+"时",10.5,muted);
                    Canvas.SetLeft(hl,leftW+h*stepX);Canvas.SetTop(hl,0);
                    canvas.Children.Add(hl);
                }
                var nowTime=Now;
                for(int row=0;row<rowCount;row++) {
                    DateTime d=wStart.AddDays(row);
                    var wl=NumText(d.ToString("MM/dd ")+weekNames[(int)d.DayOfWeek],10.5,d==nowTime.Date?mint:muted);
                    Canvas.SetLeft(wl,0);Canvas.SetTop(wl,topH+row*stepY-1);
                    canvas.Children.Add(wl);
                    for(int col=0;col<24;col++) {
                        var arr=new double[pCount];
                        double val=0;
                        for(int k=0;k<pCount;k++){arr[k]=hourMap[row,col,k];val+=arr[k];}
                        int lvl=val<=0?0:val<=t1?1:val<=t2?2:val<=t3?3:4;
                        bool isFuture=d>nowTime.Date || (d==nowTime.Date && col>nowTime.Hour);
                        var normalBorder=ColorOf(lvl==0?"#1E2A3C":heatColors[lvl]);
                        var sq=new Border {
                            Width=cellW,Height=cellH,
                            CornerRadius=new CornerRadius(2.5),
                            Background=ColorOf(heatColors[lvl]),
                            BorderBrush=normalBorder,
                            BorderThickness=new Thickness(1),
                            Opacity=isFuture?0.3:1.0
                        };
                        string tipTitle=String.Format("{0:yyyy/MM/dd} {1}  {2:00}:00 – {2:00}:59",d,weekNames[(int)d.DayOfWeek],col);
                        if(val>0) {
                            sq.Cursor=System.Windows.Input.Cursors.Hand;
                            DateTime pickedDate=d;
                            sq.MouseLeftButtonUp+=(s,e)=>{
                                selectedMode=0;selectedStart=selectedEnd=pickedDate;scope=4;DisplayReport();
                            };
                            sq.ToolTip=ChartTooltip(tipTitle,arr,val,responses,money);
                        } else {
                            sq.ToolTip=Text(tipTitle+(isFuture?"\n尚未到达":"\n该小时暂无用量"),11.5,muted);
                        }
                        ToolTipService.SetInitialShowDelay(sq,60);
                        sq.MouseEnter+=(s,e)=>{sq.BorderBrush=ColorOf("#8CF0D8");sq.BorderThickness=new Thickness(1.2);};
                        sq.MouseLeave+=(s,e)=>{sq.BorderBrush=normalBorder;sq.BorderThickness=new Thickness(1);};
                        Canvas.SetLeft(sq,leftW+col*stepX);
                        Canvas.SetTop(sq,topH+row*stepY);
                        canvas.Children.Add(sq);
                    }
                }
                string totalStr=money?Money(heatTotal):Compact(heatTotal,false,"")+(responses?" 次":" Token");
                footSummary=String.Format("{0}活跃 {1} 小时  ·  累计 {2}",(scope==1?"本周":days+" 天"),activeHours,totalStr);
            } else if(isMonthHeat) {
                bool fullMonth=scope==2 || (scope==4 && selectedMode==1);
                DateTime mStart=fullMonth?new DateTime(from.Year,from.Month,1):from;
                int colCount=fullMonth?DateTime.DaysInMonth(mStart.Year,mStart.Month):days;
                var bucketMap=new double[colCount,8,pCount];
                foreach(var r in heatSource) {
                    int pIdx=IndexOfPlatform(r.platform);
                    if(pIdx<0)continue;
                    var t=DateTime.ParseExact(r.hour,"yyyy-MM-dd'T'HH",System.Globalization.CultureInfo.InvariantCulture);
                    int cIdx=(t.Date-mStart).Days;
                    int bIdx=t.Hour/3;
                    if(cIdx>=0 && cIdx<colCount && bIdx>=0 && bIdx<8) {
                        bucketMap[cIdx,bIdx,pIdx]+=responses?r.calls:money?r.cost:r.total;
                    }
                }
                var positives=new List<double>();
                int activeDays=0;
                double heatTotal=0;
                for(int c=0;c<colCount;c++) {
                    double daySum=0;
                    for(int b=0;b<8;b++) {
                        double s=0;
                        for(int k=0;k<pCount;k++) s+=bucketMap[c,b,k];
                        if(s>0){positives.Add(s);daySum+=s;heatTotal+=s;}
                    }
                    if(daySum>0) activeDays++;
                }
                ComputeHeatThresholds(positives,out t1,out t2,out t3);

                double leftW=42,topH=18,stepY=16,cellH=13;
                double stepX=Math.Min(36,Math.Max(18,Math.Floor(780.0/colCount)));
                double cellW=stepX-4;
                canvas=new Canvas{Width=leftW+colCount*stepX-4,Height=topH+8*stepY-3};

                int lastTickCol=-10;
                int minStride=fullMonth?4:Math.Max(2,(int)Math.Ceiling(colCount/8.0));
                for(int c=0;c<colCount;c++) {
                    DateTime d=mStart.AddDays(c);
                    bool show=fullMonth
                        ?(d.Day==1 || d.Day%5==0 || (d.Day==colCount && c-lastTickCol>=2))
                        :(c==0 || c-lastTickCol>=minStride);
                    if(show) {
                        var dl=NumText(fullMonth?d.Day+"日":d.ToString("MM/dd"),10.5,muted);
                        Canvas.SetLeft(dl,leftW+c*stepX);Canvas.SetTop(dl,0);
                        canvas.Children.Add(dl);
                        lastTickCol=c;
                    }
                }
                int[] hourTicks={0,2,4,6};
                foreach(int r in hourTicks) {
                    var hl=NumText((r*3).ToString("00")+"时",10,muted);
                    Canvas.SetLeft(hl,0);Canvas.SetTop(hl,topH+r*stepY-1);
                    canvas.Children.Add(hl);
                }
                var nowTime=Now;
                for(int col=0;col<colCount;col++) {
                    DateTime d=mStart.AddDays(col);
                    for(int row=0;row<8;row++) {
                        int hStart=row*3,hEnd=row*3+2;
                        var arr=new double[pCount];
                        double val=0;
                        for(int k=0;k<pCount;k++){arr[k]=bucketMap[col,row,k];val+=arr[k];}
                        int lvl=val<=0?0:val<=t1?1:val<=t2?2:val<=t3?3:4;
                        bool isFuture=d>nowTime.Date || (d==nowTime.Date && hStart>nowTime.Hour);
                        var normalBorder=ColorOf(lvl==0?"#1E2A3C":heatColors[lvl]);
                        var sq=new Border {
                            Width=cellW,Height=cellH,
                            CornerRadius=new CornerRadius(2.5),
                            Background=ColorOf(heatColors[lvl]),
                            BorderBrush=normalBorder,
                            BorderThickness=new Thickness(1),
                            Opacity=isFuture?0.3:1.0
                        };
                        string tipTitle=String.Format("{0:yyyy/MM/dd} {1}  {2:00}:00 – {3:00}:59",d,weekNames[(int)d.DayOfWeek],hStart,hEnd);
                        if(val>0) {
                            sq.Cursor=System.Windows.Input.Cursors.Hand;
                            DateTime pickedDate=d;
                            sq.MouseLeftButtonUp+=(s,e)=>{
                                selectedMode=0;selectedStart=selectedEnd=pickedDate;scope=4;DisplayReport();
                            };
                            sq.ToolTip=ChartTooltip(tipTitle,arr,val,responses,money);
                        } else {
                            sq.ToolTip=Text(tipTitle+(isFuture?"\n尚未到达":"\n该时段暂无用量"),11.5,muted);
                        }
                        ToolTipService.SetInitialShowDelay(sq,60);
                        sq.MouseEnter+=(s,e)=>{sq.BorderBrush=ColorOf("#8CF0D8");sq.BorderThickness=new Thickness(1.2);};
                        sq.MouseLeave+=(s,e)=>{sq.BorderBrush=normalBorder;sq.BorderThickness=new Thickness(1);};
                        Canvas.SetLeft(sq,leftW+col*stepX);
                        Canvas.SetTop(sq,topH+row*stepY);
                        canvas.Children.Add(sq);
                    }
                }
                string totalStr=money?Money(heatTotal):Compact(heatTotal,false,"")+(responses?" 次":" Token");
                footSummary=String.Format("{0}活跃 {1} 天（每格 3 小时）  ·  累计 {2}",(fullMonth?mStart.ToString("M 月"):days+" 天"),activeDays,totalStr);
            } else {
                DateTime gridStart=heatEnd.AddDays(-(int)heatEnd.DayOfWeek-52*7);
                var dayMap=new Dictionary<string,double[]>();
                foreach(var r in heatSource) {
                    int pIdx=IndexOfPlatform(r.platform);
                    if(pIdx<0)continue;
                    string dKey=r.hour.Substring(0,10);
                    double[] arr;
                    if(!dayMap.TryGetValue(dKey,out arr)) {arr=new double[pCount];dayMap[dKey]=arr;}
                    arr[pIdx]+=responses?r.calls:money?r.cost:r.total;
                }
                var positives=new List<double>();
                int activeDays=0;
                double heatTotal=0;
                for(DateTime d=gridStart;d<=heatEnd;d=d.AddDays(1)) {
                    double[] arr;
                    if(dayMap.TryGetValue(d.ToString("yyyy-MM-dd"),out arr)) {
                        double s=arr.Sum();
                        if(s>0){positives.Add(s);activeDays++;heatTotal+=s;}
                    }
                }
                ComputeHeatThresholds(positives,out t1,out t2,out t3);
                const double cell=13,step=16,leftW=34,topH=18;
                canvas=new Canvas{Width=leftW+53*step-3,Height=topH+7*step-3};

                int lastMonth=-1;
                double lastLabelX=-100;
                for(int col=0;col<53;col++) {
                    DateTime weekStart=gridStart.AddDays(col*7);
                    if(weekStart>heatEnd)break;
                    int m=weekStart.Month;
                    bool showMonth=(col==0) || (m!=lastMonth);
                    if(col==0) {
                        DateTime nextWeek=gridStart.AddDays(7);
                        if(nextWeek.Month!=m && step<36) showMonth=false;
                    }
                    double x=leftW+col*step;
                    if(showMonth && x-lastLabelX>=36) {
                        var ml=Text(m+"月",10.5,muted);
                        Canvas.SetLeft(ml,x);Canvas.SetTop(ml,0);
                        canvas.Children.Add(ml);
                        lastLabelX=x;
                    }
                    lastMonth=m;
                }
                for(int row=0;row<7;row++) {
                    if(row!=1 && row!=3 && row!=5)continue;
                    var wl=Text(weekNames[row],10.5,muted);
                    Canvas.SetLeft(wl,0);Canvas.SetTop(wl,topH+row*step-1);
                    canvas.Children.Add(wl);
                }
                for(int col=0;col<53;col++) {
                    for(int row=0;row<7;row++) {
                        DateTime date=gridStart.AddDays(col*7+row);
                        if(date>heatEnd)continue;
                        string dKey=date.ToString("yyyy-MM-dd");
                        double[] arr;
                        double val=dayMap.TryGetValue(dKey,out arr)?arr.Sum():0;
                        int lvl=val<=0?0:val<=t1?1:val<=t2?2:val<=t3?3:4;
                        bool picked=scope==4 && selectedMode==0 && selectedStart==date;
                        var normalBorder=ColorOf(picked?"#F2F5F9":lvl==0?"#1E2A3C":heatColors[lvl]);
                        var sq=new Border {
                            Width=cell,Height=cell,
                            CornerRadius=new CornerRadius(2.5),
                            Background=ColorOf(heatColors[lvl]),
                            BorderBrush=normalBorder,
                            BorderThickness=new Thickness(picked?1.5:1)
                        };
                        if(val>0) {
                            sq.Cursor=System.Windows.Input.Cursors.Hand;
                            DateTime pickedDate=date;
                            sq.MouseLeftButtonUp+=(s,e)=>{
                                selectedMode=0;selectedStart=selectedEnd=pickedDate;scope=4;DisplayReport();
                            };
                            sq.ToolTip=ChartTooltip(date.ToString("yyyy/MM/dd")+" · "+weekNames[row],arr,val,responses,money);
                        } else {
                            sq.ToolTip=Text(date.ToString("yyyy/MM/dd")+" · "+weekNames[row]+"\n当日暂无用量",11.5,muted);
                        }
                        ToolTipService.SetInitialShowDelay(sq,60);
                        sq.MouseEnter+=(s,e)=>{sq.BorderBrush=ColorOf("#8CF0D8");sq.BorderThickness=new Thickness(1.2);};
                        sq.MouseLeave+=(s,e)=>{sq.BorderBrush=normalBorder;sq.BorderThickness=new Thickness(picked?1.5:1);};
                        Canvas.SetLeft(sq,leftW+col*step);
                        Canvas.SetTop(sq,topH+row*step);
                        canvas.Children.Add(sq);
                    }
                }
                string totalStr=money?Money(heatTotal):Compact(heatTotal,false,"")+(responses?" 次":" Token");
                footSummary=String.Format("{0}活跃 {1} 天  ·  累计 {2}",heatSpanLabel,activeDays,totalStr);
            }

            var vb=new Viewbox{
                Stretch=Stretch.Uniform,
                MaxHeight=172,
                HorizontalAlignment=HorizontalAlignment.Stretch,
                Margin=new Thickness(0,14,0,0),
                Child=canvas
            };
            box.Children.Add(vb);

            var foot=Columns(1,0);
            foot.Margin=new Thickness(0,10,0,0);
            Put(foot,0,NumText(footSummary,11,muted));
            var scaleRow=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var lessTxt=Text("少",10.5,dim);lessTxt.Margin=new Thickness(0,0,6,0);
            scaleRow.Children.Add(lessTxt);
            for(int l=0;l<5;l++) {
                var sb=new Border{
                    Width=11,Height=11,CornerRadius=new CornerRadius(2.5),
                    Background=ColorOf(heatColors[l]),
                    BorderBrush=ColorOf(l==0?"#1E2A3C":heatColors[l]),
                    BorderThickness=new Thickness(1),
                    Margin=new Thickness(2,0,2,0)
                };
                scaleRow.Children.Add(sb);
            }
            var moreTxt=Text("多",10.5,dim);moreTxt.Margin=new Thickness(6,0,0,0);
            scaleRow.Children.Add(moreTxt);
            Put(foot,1,scaleRow);
            box.Children.Add(foot);
            return GlassCard(box,18,14,false);
        }

        var chartArea=Columns(1,0);
        chartArea.Margin=new Thickness(0,14,0,0);
        var plotLayer=new Grid{Height=136};

        var guides=new Grid{IsHitTestVisible=false};
        guides.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        guides.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
        var topGuide=new Border{Height=1,Background=ColorOf("#1E2B3E"),VerticalAlignment=VerticalAlignment.Top};
        var midGuide=new Border{Height=1,Background=ColorOf("#1E2B3E"),VerticalAlignment=VerticalAlignment.Top};
        var baseLine=new Border{Height=1,Background=ColorOf("#364862"),VerticalAlignment=VerticalAlignment.Bottom};
        Grid.SetRow(topGuide,0);Grid.SetRow(midGuide,1);Grid.SetRow(baseLine,1);
        guides.Children.Add(topGuide);guides.Children.Add(midGuide);guides.Children.Add(baseLine);
        plotLayer.Children.Add(guides);

        var plot=new Grid();
        int stride=monthly?1:Math.Max(1,(int)Math.Ceiling(count/10.0));
        for(int i=0;i<count;i++) {
            plot.ColumnDefinitions.Add(new ColumnDefinition());
            var date=from.AddDays(hourly?0:i*span);
            string label=hourly?i.ToString("00")+"时":date.ToString("MM/dd");
            string title=monthly?from.AddMonths(i).ToString("yyyy 年 M 月"):hourly?label:date.ToString("yyyy/MM/dd")+(span>1?" – "+from.AddDays(Math.Min(days-1,(i+1)*span-1)).ToString("MM/dd"):"");
            var colVals=new double[pCount];
            for(int k=0;k<pCount;k++) colVals[k]=data[i,k];
            double totalAt=sumAt(i);

            var hover=new Border{
                Background=Brushes.Transparent,
                CornerRadius=new CornerRadius(6),
                Margin=new Thickness(1,0,1,0),
                Padding=new Thickness(2,0,2,0)
            };
            hover.ToolTip=ChartTooltip(title,colVals,totalAt,responses,money);
            ToolTipService.SetInitialShowDelay(hover,70);
            hover.MouseEnter+=(s,e)=>hover.Background=ColorOf("#14FFFFFF");
            hover.MouseLeave+=(s,e)=>hover.Background=Brushes.Transparent;

            var holder=new Grid{VerticalAlignment=VerticalAlignment.Bottom,MaxWidth=46};
            var stack=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom};
            int topK=-1;
            for(int k=pCount-1;k>=0;k--) {
                if(data[i,k]>0){topK=k;break;}
            }
            for(int k=pCount-1;k>=0;k--) {
                if(data[i,k]<=0)continue;
                double h=peak>0?Math.Max(2,data[i,k]*124/peak):0;
                bool isTop=k==topK;
                var segBar=new Border{
                    Background=ColorOf(allPlatforms[k].accent),
                    Height=h,
                    Margin=new Thickness(0,isTop?0:1,0,0),
                    CornerRadius=isTop?new CornerRadius(4,4,1,1):new CornerRadius(1)
                };
                stack.Children.Add(segBar);
            }
            holder.Children.Add(stack);
            hover.Child=holder;
            Put(plot,i,hover);
        }
        plotLayer.Children.Add(plot);
        Put(chartArea,0,plotLayer);

        string sym=cny?"¥":"$";
        var yAxis=new Grid{Width=50,Margin=new Thickness(8,0,0,0)};
        var yTop=NumText(peak>0?Compact(peak,money,sym):"—",10.5,dim);
        yTop.VerticalAlignment=VerticalAlignment.Top;yTop.HorizontalAlignment=HorizontalAlignment.Right;
        var yMid=NumText(peak>0?Compact(peak/2.0,money,sym):"",10.5,dim);
        yMid.VerticalAlignment=VerticalAlignment.Center;yMid.HorizontalAlignment=HorizontalAlignment.Right;
        var yBot=NumText(money?sym+"0":"0",10.5,dim);
        yBot.VerticalAlignment=VerticalAlignment.Bottom;yBot.HorizontalAlignment=HorizontalAlignment.Right;
        yAxis.Children.Add(yTop);yAxis.Children.Add(yMid);yAxis.Children.Add(yBot);
        Put(chartArea,1,yAxis);
        box.Children.Add(chartArea);

        var axisWrap=Columns(1,0);
        axisWrap.Margin=new Thickness(0,6,0,0);
        var axis=new Grid {Height=18};
        for(int i=0;i<count;i+=stride) {
            axis.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Min(stride,count-i),GridUnitType.Star)});
            var tick=NumText(monthly?(i+1)+"月":hourly?i.ToString("00")+"时":from.AddDays(i*span).ToString("MM/dd"),10.5,dim);
            if(stride==1) tick.HorizontalAlignment=HorizontalAlignment.Center;
            if(count-i>=stride || count<12) Put(axis,i/stride,tick);
        }
        Put(axisWrap,0,axis);
        Put(axisWrap,1,new Border{Width=58});
        box.Children.Add(axisWrap);
        return GlassCard(box,18,14,false);
    }
    void AddBlock(FrameworkElement el) {el.Margin=new Thickness(0,0,0,14);content.Children.Add(el);}
    void DisplayReport() {
        UpdatePeriod();if(report==null)return;
        double scroll=((ScrollViewer)content.Parent).VerticalOffset;
        content.Children.Clear();
        var today=Now.Date;
        var included=report.rows.Where(r=>visible.Contains(r.platform)).ToList();

        string syncMsg=String.Format("已同步 · 北京时间 {0:MM-dd HH:mm:ss}  ·  {1} 份日志  ·  每 30 秒刷新",lastUpdate,visible.Sum(k=>FileCount(k)));
        if(report.errors>0) SetSyncState(2,syncMsg+"\n"+report.errors+" 项读取异常");
        else if(report.skippedZstd) SetSyncState(2,syncMsg+"\n当前 Node 版本不支持 .zst/.zstd 压缩日志，已跳过部分压缩会话；升级 Node 24+ 或在「程序文件」放入便携 node.exe 即可完整统计");
        else SetSyncState(1,syncMsg+"\n读取正常");

        var earliest=included.Count==0?today:DateTime.ParseExact(included.Min(r=>r.hour).Substring(0,10),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        DateTime from,through;
        Period(today,earliest,out from,out through);
        string range=from==through?from.ToString("yyyy/MM/dd"):from.ToString("yyyy/MM/dd")+" – "+through.ToString(from.Year==through.Year?"MM/dd":"yyyy/MM/dd");
        var start=from.ToString("yyyy-MM-dd");var end=through.AddDays(1).ToString("yyyy-MM-dd");
        var rows=included.Where(r=>string.CompareOrdinal(r.hour,start)>=0 && string.CompareOrdinal(r.hour,end)<0).ToList();
        var full=rows;
        if(filterKey!=null && !visible.Contains(filterKey)) filterKey=null;
        if(filterKey!=null) rows=full.Where(r=>r.platform==filterKey).ToList();
        var all=new Totals(rows);
        var fullTotals=new Totals(full);
        bool onlyCalls=OnlyQoder() && all.total==0;

        // Hero 汇总卡片
        var heroGrid=new Grid();
        heroGrid.Children.Add(new Border{Background=heroGlow1,CornerRadius=new CornerRadius(15),IsHitTestVisible=false});
        heroGrid.Children.Add(new Border{Background=heroGlow2,CornerRadius=new CornerRadius(15),IsHitTestVisible=false});

        var sum=Columns(1.65,0,1.15,0,.95);
        sum.Margin=new Thickness(22,19,22,19);

        // 列 1: 总量
        var c1=new StackPanel();
        var c1Top=new StackPanel{Orientation=Orientation.Horizontal};
        c1Top.Children.Add(Text(onlyCalls?"响应次数":filterKey!=null?FindPlatform(filterKey).name+" 用量":"总 Token",12.5,muted,true));
        var rangePill=Pill(range,"#121C2A","#9BA8BE","#27374D",10.5);
        rangePill.Margin=new Thickness(8,0,0,0);
        c1Top.Children.Add(rangePill);
        if(filterKey!=null) {
            var clearBtn=Pill("筛选中 · 恢复 ×","#18383C",mint,"#2E6C64",10.5);
            clearBtn.Margin=new Thickness(6,0,0,0);
            clearBtn.Cursor=System.Windows.Input.Cursors.Hand;
            clearBtn.MouseLeftButtonUp+=(s,e)=>{filterKey=null;DisplayReport();};
            c1Top.Children.Add(clearBtn);
        }
        c1.Children.Add(c1Top);
        var c1Val=NumText(onlyCalls?N(all.calls):N(all.total),29,ink,true);
        c1Val.Margin=new Thickness(0,6,0,6);
        c1.Children.Add(c1Val);
        string c1Sub=onlyCalls?"日志未提供有效 Token 数":
            String.Format("非缓存 {0}  ·  命中 {1}  ·  输出 {2}",Compact(all.raw,false,""),all.Rate,Compact(all.output,false,""));
        c1.Children.Add(Text(c1Sub,11.5,muted));
        Put(sum,0,c1);

        Put(sum,1,new Border{Width=1,Background=ColorOf("#253449"),Margin=new Thickness(18,4,18,4)});

        // 列 2: API 等价费用
        var c2=new StackPanel();
        var c2Top=new StackPanel{Orientation=Orientation.Horizontal};
        c2Top.Children.Add(Text("API 等价费用",12.5,muted,true));
        var curPill=Pill(cny?"CNY ⇄":"USD ⇄","#142530",mint,"#2B4D54",10.5);
        curPill.Margin=new Thickness(8,0,0,0);
        curPill.Cursor=System.Windows.Input.Cursors.Hand;
        curPill.ToolTip="点击切换人民币 / 美元显示";
        curPill.MouseLeftButtonUp+=(s,e)=>{cny=!cny;DisplayReport();};
        c2Top.Children.Add(curPill);
        c2.Children.Add(c2Top);
        var c2Val=NumText(Price(all,Money),29,mint,true);
        c2Val.Margin=new Thickness(0,8,0,0);
        c2.Children.Add(c2Val);
        Put(sum,2,c2);

        Put(sum,3,new Border{Width=1,Background=ColorOf("#253449"),Margin=new Thickness(18,4,18,4)});

        // 列 3: 未定价
        var c3=new StackPanel();
        c3.Children.Add(Text("未定价 Token",12.5,muted,true));
        var c3Val=NumText(onlyCalls?"—":N(all.missing),27,all.missing>0?ink:muted,true);
        c3Val.Margin=new Thickness(0,8,0,0);
        c3.Children.Add(c3Val);
        Put(sum,4,c3);

        heroGrid.Children.Add(sum);
        AddBlock(GlassCard(heroGrid,0,16,true));

        // 平台卡片网格
        bool fullOnlyCalls=OnlyQoder() && fullTotals.total==0;
        long grandTotal=fullOnlyCalls?fullTotals.calls:fullTotals.total;
        int visCount=allPlatforms.Count(p=>visible.Contains(p.key));
        var platforms=new System.Windows.Controls.Primitives.UniformGrid {Columns=visCount==4?2:Math.Min(3,Math.Max(1,visCount))};
        foreach(var p in allPlatforms)
            if(visible.Contains(p.key)) platforms.Children.Add(Platform(p,new Totals(full.Where(r=>r.platform==p.key)),grandTotal,fullOnlyCalls));
        platforms.Margin=new Thickness(-5,-5,-5,9);content.Children.Add(platforms);

        // 趋势图
        AddBlock(Chart(rows,included,from,through));

        // 模型明细表
        var table=new StackPanel();
        var tableHead=Columns(1,0);
        Put(tableHead,0,Text("模型明细",15.5,soft,true));
        var grouped=rows.GroupBy(r=>new {r.platform,r.model})
            .Select(g=>new {Platform=g.Key.platform,Model=g.Key.model,Stats=new Totals(g)}).ToList();
        Put(tableHead,1,Pill(grouped.Count+" 个模型","#121C2A",muted,"#26364D",11));
        table.Children.Add(tableHead);

        Func<string,int,TextBlock> sortHeader=(title,colIdx)=>{
            string arrow=sortCol==colIdx?(sortAsc?" ▴":" ▾"):"";
            var tb=Text(title+arrow,11.5,sortCol==colIdx?mint:muted,sortCol==colIdx);
            tb.TextAlignment=TextAlignment.Right;
            tb.Cursor=System.Windows.Input.Cursors.Hand;
            tb.ToolTip="点击按"+title+"排序";
            tb.MouseLeftButtonUp+=(s,e)=>{
                if(sortCol==colIdx) sortAsc=!sortAsc;
                else {sortCol=colIdx;sortAsc=false;}
                DisplayReport();
            };
            return tb;
        };

        var headerRow=Columns(2.3,1.05,1.05,1.0,.85,.85,.95);
        headerRow.Margin=new Thickness(10,8,10,8);
        Put(headerRow,0,Text("平台 / 模型",11.5,muted,true));
        Put(headerRow,1,onlyCalls?Text("响应次数",11.5,muted,true):sortHeader("总 Token",0));
        var h2=Text("非缓存输入",11.5,muted,true);h2.TextAlignment=TextAlignment.Right;Put(headerRow,2,h2);
        var h3=Text("缓存读取",11.5,muted,true);h3.TextAlignment=TextAlignment.Right;Put(headerRow,3,h3);
        var h4=Text("输出",11.5,muted,true);h4.TextAlignment=TextAlignment.Right;Put(headerRow,4,h4);
        Put(headerRow,5,sortHeader("命中率",1));
        Put(headerRow,6,sortHeader("估算费用",2));
        if(onlyCalls)((TextBlock)headerRow.Children[1]).TextAlignment=TextAlignment.Right;
        table.Children.Add(new Border{Background=ColorOf("#0E1622"),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,12,0,4),Child=headerRow});

        if(sortCol==0) grouped=sortAsc?grouped.OrderBy(x=>x.Stats.total).ThenBy(x=>x.Stats.calls).ToList():grouped.OrderByDescending(x=>x.Stats.total).ThenByDescending(x=>x.Stats.calls).ToList();
        else if(sortCol==1) grouped=sortAsc?grouped.OrderBy(x=>x.Stats.HitRatio).ThenByDescending(x=>x.Stats.total).ToList():grouped.OrderByDescending(x=>x.Stats.HitRatio).ThenByDescending(x=>x.Stats.total).ToList();
        else grouped=sortAsc?grouped.OrderBy(x=>x.Stats.cost).ThenByDescending(x=>x.Stats.total).ToList():grouped.OrderByDescending(x=>x.Stats.cost).ThenByDescending(x=>x.Stats.total).ToList();

        long maxModelTotal=grouped.Count==0?0:grouped.Max(x=>x.Stats.total);

        for(int idx=0;idx<grouped.Count;idx++) {
            var item=grouped[idx];
            var t=item.Stats;
            string name=item.Model;
            var pDef=FindPlatform(item.Platform);
            string accent=pDef.accent;
            string pName=pDef.name;

            var rowGrid=Columns(2.3,1.05,1.05,1.0,.85,.85,.95);
            rowGrid.Margin=new Thickness(10,9,10,9);

            // 第 1 列：收敛用色（小圆点 + 柔和平台标签 + 白色模型名 + 占比微条）
            var mCol=new StackPanel();
            var mTop=new StackPanel{Orientation=Orientation.Horizontal};
            var mDot=Dot(accent,7);mDot.Margin=new Thickness(0,0,7,0);
            mTop.Children.Add(mDot);
            var pTag=Pill(pName,"#1F2B3D",muted,null,10);
            pTag.Margin=new Thickness(0,0,8,0);
            mTop.Children.Add(pTag);
            var mName=Text(name=="unknown"?"未记录模型":name,12.5,soft,true);
            mName.ToolTip=pName+" / "+(name=="unknown"?"未记录模型":name);
            mTop.Children.Add(mName);
            mCol.Children.Add(mTop);
            if(maxModelTotal>0 && t.total>0) {
                double rRatio=Math.Max(0.02,(double)t.total/maxModelTotal);
                var barWrap=Columns(rRatio,Math.Max(0,1-rRatio));
                barWrap.Margin=new Thickness(14,4,24,0);
                Put(barWrap,0,new Border{Height=2,Background=ColorOf(accent),Opacity=0.65,CornerRadius=new CornerRadius(1)});
                mCol.Children.Add(barWrap);
            }
            Put(rowGrid,0,mCol);

            if(t.total==0) {
                var cCalls=NumText(N(t.calls)+" 次",12.5,ink,true);cCalls.TextAlignment=TextAlignment.Right;Put(rowGrid,1,cCalls);
                for(int col=2;col<=6;col++) {
                    var dash=NumText("—",12,dim);dash.TextAlignment=TextAlignment.Right;Put(rowGrid,col,dash);
                }
            } else {
                var cTot=NumText(N(t.total),12.5,ink,true);cTot.TextAlignment=TextAlignment.Right;Put(rowGrid,1,cTot);
                var cRaw=NumText(N(t.raw),12,muted);cRaw.TextAlignment=TextAlignment.Right;Put(rowGrid,2,cRaw);
                var cHit=NumText(N(t.hit),12,muted);cHit.TextAlignment=TextAlignment.Right;Put(rowGrid,3,cHit);
                var cOut=NumText(N(t.output),12,muted);cOut.TextAlignment=TextAlignment.Right;Put(rowGrid,4,cOut);
                var cRate=NumText(t.Rate,12,t.HitRatio>=0.7?mint:ink,t.HitRatio>=0.7);cRate.TextAlignment=TextAlignment.Right;Put(rowGrid,5,cRate);

                if(name=="codex-auto-review") {
                    var freePill=Pill("免费","#152D2C",mint,"#24504A",10.5);
                    freePill.HorizontalAlignment=HorizontalAlignment.Right;
                    Put(rowGrid,6,freePill);
                } else if(t.missing>0) {
                    string clickModel=name;
                    var missPill=Pill("未定价","#2B2318","#FFBA78","#463823",10.5);
                    missPill.HorizontalAlignment=HorizontalAlignment.Right;
                    missPill.Cursor=System.Windows.Input.Cursors.Hand;
                    missPill.ToolTip="点击为该模型设置自定义单价";
                    missPill.MouseLeftButtonUp+=(s,e)=>Settings(true,clickModel=="unknown"?null:clickModel);
                    Put(rowGrid,6,missPill);
                } else {
                    var cCost=NumText(Money(t.cost),12.5,ink,true);cCost.TextAlignment=TextAlignment.Right;
                    ModelPriceInfo mpi;
                    if(report!=null && report.modelPricing!=null && report.modelPricing.TryGetValue(name,out mpi) && mpi!=null && mpi.rate!=null && mpi.rate.Length==3) {
                        string srcLabel=mpi.source=="custom"?"自定义单价":mpi.source=="online"?("在线匹配 · "+mpi.matched):"内置规则";
                        var tip=new StackPanel{MinWidth=180};
                        var tHead=Text(srcLabel,12,mpi.source=="online"?mint:mpi.source=="custom"?"#78B7FF":soft,true);
                        tHead.Margin=new Thickness(0,0,0,4);
                        tip.Children.Add(tHead);
                        tip.Children.Add(NumText(String.Format("输入 ${0}  ·  缓存 ${1}  ·  输出 ${2}",FmtRate(mpi.rate[0]),FmtRate(mpi.rate[1]),FmtRate(mpi.rate[2])),11.5,muted));
                        var unitNote=Text("单位：美元 / 百万 Token（点击可修改）",10.5,dim);
                        unitNote.Margin=new Thickness(0,4,0,0);
                        tip.Children.Add(unitNote);
                        cCost.ToolTip=tip;
                        cCost.Cursor=System.Windows.Input.Cursors.Hand;
                        string clickModel=name;
                        cCost.MouseLeftButtonUp+=(s,e)=>Settings(true,clickModel);
                    }
                    Put(rowGrid,6,cCost);
                }
            }

            if(idx>0) table.Children.Add(new Border{Height=1,Background=ColorOf("#1A2537"),Margin=new Thickness(8,0,8,0)});
            var rowWrap=new Border{CornerRadius=new CornerRadius(8),Background=Brushes.Transparent,Child=rowGrid};
            rowWrap.MouseEnter+=(s,e)=>rowWrap.Background=ColorOf("#1A2639");
            rowWrap.MouseLeave+=(s,e)=>rowWrap.Background=Brushes.Transparent;
            table.Children.Add(rowWrap);
        }

        if(rows.Count==0) {
            var empty=Text("该时段暂无用量记录。",13.5,muted);
            empty.Margin=new Thickness(10,14,10,6);
            table.Children.Add(empty);
        }
        AddBlock(GlassCard(table,18,14,false));

        var footnote=Text("* 费用仅含已定价用量。"+(rows.Any(r=>r.platform=="Q" && r.total==0)?"Qoder 无有效 Token 时仅展示响应次数。":"")+
            (rows.Any(r=>r.model.StartsWith("deepseek-"))?"DeepSeek 按当前工作日峰谷价估算，未扣除节假日。":""),11.5,dim);
        footnote.Margin=new Thickness(4,0,4,6);
        content.Children.Add(footnote);

        var day=new Totals(included.Where(r=>r.hour.StartsWith(today.ToString("yyyy-MM-dd"))));
        tray.Text=visible.Count==1 && visible.Contains("Q") && day.total==0
            ?"今日  "+N(day.calls)+" 次响应"
            :"今日  "+N(day.total)+" Token\nAPI 估算  "+Price(day,Money);
        ((ScrollViewer)content.Parent).ScrollToVerticalOffset(scroll);
    }
    [STAThread]
    static void Main() {
        string fullPath=Path.GetFullPath(typeof(Meter).Assembly.Location).ToLowerInvariant();
        uint hash=2166136261u;
        foreach(char ch in fullPath) {hash^=ch;hash*=16777619u;}
        string mutexName="Local\\TokenFlow_"+hash.ToString("x8");
        string wakeName=mutexName+"_Wake";
        bool first;
        using(var mutex=new System.Threading.Mutex(true,mutexName,out first)) {
            if(!first) {
                try {
                    using(var wake=System.Threading.EventWaitHandle.OpenExisting(wakeName)) {
                        wake.Set();
                    }
                } catch {}
                return;
            }
            using(var wake=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,wakeName)) {
                var app=new Application();
                app.Run(new Meter(wake));
            }
        }
    }
}
