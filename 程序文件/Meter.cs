using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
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
public class Report {
    public Dictionary<string,int> files;
    public int errors;
    public List<Row> rows;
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
    const string mint="#59E1C0", purple="#B4A0FF", ink="#F2F5F9", muted="#9BA8BE", dim="#6E7E96", card="#162030", bg="#0B1018";
    readonly StackPanel content=new StackPanel();
    readonly TextBlock status=Text("",12,muted);
    readonly TextBlock statusRight=Text("每 30 秒自动刷新",12,"#7C8B9E");
    readonly Border statusDot=new Border {Width=7,Height=7,CornerRadius=new CornerRadius(4),Background=ColorOf(mint),Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};

    readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
    readonly DispatcherTimer timer=new DispatcherTimer();
    Process worker;
    Report report;
    int scope=3;
    int sortCol=0;
    bool sortAsc=false;
    bool busy,quit,cny,chartMoney;
    double fx;
    DateTime started;
    static Brush ColorOf(string code) {
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(code);
        b.Freeze();return b;
    }
    static TextBlock Text(string label,double size=13,string color=ink,bool bold=false) {
        return new TextBlock {Text=label, FontSize=size,Foreground=ColorOf(color),
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static TextBlock NumText(string label,double size=13,string color=ink,bool bold=false) {
        var tb=Text(label,size,color,bold);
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
        var b=new Button {Content=title,Background=ColorOf("#243246"),Foreground=ColorOf(ink),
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
    readonly string selectionPath=Path.Combine(Path.GetDirectoryName(typeof(Meter).Assembly.Location),"显示平台.txt");
    HashSet<string> visible=new HashSet<string>(keys);

    DateTime lastUpdate;
    void LoadPlatforms() {
        try {
            if(File.Exists(selectionPath)) {
                var saved=new HashSet<string>(File.ReadAllLines(selectionPath).Intersect(keys));
                if(saved.Count!=0)visible=saved;
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    void SavePlatforms(HashSet<string> chosen) {
        if(chosen.Count==0)return;
        string temp=selectionPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllLines(temp,keys.Where(chosen.Contains));
            if(File.Exists(selectionPath)) File.Replace(temp,selectionPath,null);
            else File.Move(temp,selectionPath);
        } catch(Exception e) {
            MessageBox.Show("无法保存平台设置："+e.Message);
            return;
        } finally {
            try {if(File.Exists(temp))File.Delete(temp);} catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        visible=new HashSet<string>(chosen);
        filter=-1;

        ClosePicker();
        DisplayReport();
    }
    void EditPlatforms() {
        var chosen=new HashSet<string>(visible);
        OpenModal(428);
        sheet.Children.Clear();
        var title=Columns(1,0);
        Put(title,0,Text("显示平台",18,ink,true));
        var cancel=Tile("×",ClosePicker,false,"Transparent",muted,8);
        cancel.Width=30;cancel.Height=30;cancel.FontSize=18;
        Put(title,1,cancel);
        sheet.Children.Add(title);
        var help=Text("首页、图表、费用和托盘用量只统计勾选的平台。",12,muted);
        help.Margin=new Thickness(0,6,0,14);
        sheet.Children.Add(help);
        var buttons=new List<Button>();
        var summary=Text("",12,muted);
        var save=Tile("保存",()=>SavePlatforms(chosen),true,"Transparent",bg,8);
        save.Width=84;save.Height=34;
        var toggle=Tile("全选",()=>{},false,"Transparent",mint,8);
        toggle.Width=74;toggle.Height=34;
        Action update=()=>{
            for(int i=0;i<buttons.Count;i++) {
                bool on=chosen.Contains(keys[i]);
                var row=Columns(0,1,0);
                row.Width=362;
                var dot=Dot(accents[i],8);
                dot.Margin=new Thickness(10,0,12,0);
                Put(row,0,dot);Put(row,1,Text(names[i],14,on?ink:muted,true));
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
                Put(row,2,mark);
                buttons[i].Background=ColorOf(on?"#1E2E42":"#172231");
                buttons[i].BorderBrush=ColorOf(on?"#3B5770":"#27354A");
                buttons[i].Content=row;
            }
            summary.Text=chosen.Count==0?"请至少选择一个平台":"已选择 "+chosen.Count+" 个平台";
            summary.Foreground=ColorOf(chosen.Count==0?"#FFBA78":muted);
            save.IsEnabled=chosen.Count>0;save.Opacity=save.IsEnabled?1:.4;
            toggle.Content=chosen.Count==keys.Length?"清空":"全选";
        };
        for(int i=0;i<keys.Length;i++) {
            string key=keys[i];
            var b=Tile("",()=>{
                if(!chosen.Remove(key))chosen.Add(key);
                update();
            },false,"#172231",ink,10);
            b.Height=42;b.Margin=new Thickness(0,0,0,7);
            b.BorderThickness=new Thickness(1);
            buttons.Add(b);
            System.Windows.Automation.AutomationProperties.SetName(b,names[i]);
            sheet.Children.Add(b);
        }
        toggle.Click+=(s,e)=>{
            if(chosen.Count==keys.Length)chosen.Clear();
            else chosen.UnionWith(keys);
            update();
        };
        var sep=new Border{Height=1,Background=ColorOf("#29374B"),Margin=new Thickness(0,6,0,12)};
        sheet.Children.Add(sep);
        var foot=Columns(1,0,0);
        Put(foot,0,summary);Put(foot,1,toggle);Put(foot,2,save);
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
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        Width=Math.Min(1140,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(880,SystemParameters.WorkArea.Height-28);
        MinWidth=800;MinHeight=540;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SetupTheme();
        var dock=new DockPanel {Margin=new Thickness(24,18,24,12)};
        Content=windowFrame;
        windowFrame.Child=shell;
        var head=Columns(1,0,0,0,0);
        head.Margin=new Thickness(0,0,0,16);DockPanel.SetDock(head,Dock.Top);dock.Children.Add(head);
        SetupPicker(dock);
        SetupMenus(head);SetupHeader(head);LoadPlatforms();
        var statusBar=Columns(0,1,0);
        statusBar.Margin=new Thickness(0,10,0,0);
        Put(statusBar,0,statusDot);
        Put(statusBar,1,status);
        Put(statusBar,2,statusRight);
        DockPanel.SetDock(statusBar,Dock.Bottom);dock.Children.Add(statusBar);
        dock.Children.Add(MakeViewer());
        LoadRate();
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
        Closing+=(s,e)=>{if(!quit){e.Cancel=true;Hide();}};
        Closed+=(s,e)=>{
            quit=true;timer.Stop();tray.Visible=false;tray.Dispose();trayIcon.Dispose();StopWorker();
            if(wakeEvent!=null){try{wakeEvent.Set();wakeEvent.Dispose();}catch{}}
        };
    }
    string RateFile {get{return Path.Combine(Path.GetDirectoryName(typeof(Meter).Assembly.Location),"人民币行情.txt");}}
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
    void Settings() {
        OpenModal(520);
        sheet.Children.Clear();
        var title=Columns(1,0);
        Put(title,0,Text("计价与汇率设置",18,ink,true));
        var cancel=Tile("×",ClosePicker,false,"Transparent",muted,8);
        cancel.Width=30;cancel.Height=30;cancel.FontSize=18;
        Put(title,1,cancel);
        sheet.Children.Add(title);

        var rateCardContent=new StackPanel();
        var top=Columns(1,0);
        Put(top,0,Text("美元兑人民币  ·  自动更新",14,ink,true));
        var refreshBtn=Btn("更新汇率",()=>FetchRate(true),8);
        refreshBtn.Background=ColorOf("#223045");
        refreshBtn.BorderBrush=ColorOf("#364964");
        refreshBtn.BorderThickness=new Thickness(1);
        refreshBtn.Padding=new Thickness(12,5,12,5);
        Put(top,1,refreshBtn);
        rateCardContent.Children.Add(top);

        rateInfo=NumText("",14,mint,true);
        rateInfo.Margin=new Thickness(0,8,0,6);
        rateCardContent.Children.Add(rateInfo);
        ShowRate();
        rateCardContent.Children.Add(Text("新浪财经 · 在岸人民币 · 北京时间 · 每 5 分钟查询，行情可能延迟",11,muted));
        var rateNote2=Text("所有日期按最新报价折算，断网时沿用上次报价。",11,dim);
        rateNote2.Margin=new Thickness(0,2,0,0);
        rateCardContent.Children.Add(rateNote2);

        var rateCard=new Border {
            Background=ColorOf("#0F1724"),
            BorderBrush=ColorOf("#26354A"),
            BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(12),
            Padding=new Thickness(13),
            Margin=new Thickness(0,10,0,12),
            Child=rateCardContent
        };
        sheet.Children.Add(rateCard);

        var priceTitle=Columns(1,0);
        priceTitle.Margin=new Thickness(0,0,0,6);
        Put(priceTitle,0,Text("标准 API 参考单价",14,ink,true));
        Put(priceTitle,1,Text("单位：美元 / 百万 Token",11,muted));
        sheet.Children.Add(priceTitle);

        var priceRows=new StackPanel();
        Action<string[],bool> addPriceRow=(cols,isHeader)=>{
            var g=Columns(1.7,.8,.8,.8);
            g.Margin=new Thickness(12,isHeader?7:5,12,isHeader?7:5);
            for(int i=0;i<4;i++) {
                var tb=isHeader?Text(cols[i],11,muted,true):NumText(cols[i],12,i==0?ink:muted,i==0);
                tb.TextAlignment=i==0?TextAlignment.Left:TextAlignment.Right;
                Put(g,i,tb);
            }
            if(isHeader) {
                priceRows.Children.Add(new Border{Background=ColorOf("#141F2F"),CornerRadius=new CornerRadius(8,8,0,0),Child=g});
            } else {
                priceRows.Children.Add(new Border{Height=1,Background=ColorOf("#1C283B")});
                priceRows.Children.Add(g);
            }
        };
        addPriceRow(new[]{"模型","普通输入","缓存读取","输出"},true);
        addPriceRow(new[]{"GPT-6.3 / 6.2 Astra","8","0.4","40"},false);
        addPriceRow(new[]{"GPT-6.2 Sol","2","0.1","10"},false);
        addPriceRow(new[]{"Gemini 4 Hydrogen","1.5","0.075","7.5"},false);
        addPriceRow(new[]{"Gemini 4 Neon","3","0.15","15"},false);
        addPriceRow(new[]{"Gemini 4 Carbon","4","0.2","20"},false);
        addPriceRow(new[]{"DeepSeek Flash","0.15","0.003","0.6"},false);
        addPriceRow(new[]{"DeepSeek V4 Pro","0.66","0.022","1.98"},false);

        var priceBox=new Border {
            Background=ColorOf("#0F1724"),
            BorderBrush=ColorOf("#26354A"),
            BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(12),
            Child=priceRows
        };
        sheet.Children.Add(priceBox);

        var note=Text("DeepSeek 北京时间周一至周五 9–12、14–18 时按两倍计。含 GPT 长上下文加价，按 30 分钟缓存写入估算。自动审核不计费；未定价模型只统计用量，工具费及订阅费另计。",11.5,muted);
        note.TextWrapping=TextWrapping.Wrap;
        note.LineHeight=18;
        note.Margin=new Thickness(0,12,0,0);
        sheet.Children.Add(note);
        cancel.Focus();
    }
    void StopWorker() {
        if(worker==null)return;
        try {worker.StandardInput.Close();}catch{}
        worker.Dispose();worker=null;
    }
    void RefreshData() {
        FetchRate(false);
        if(busy && DateTime.UtcNow-started<TimeSpan.FromSeconds(90))return;
        try {
            if(busy || worker==null || worker.HasExited) {
                StopWorker();
                var info=new ProcessStartInfo(@"C:\Program Files\nodejs\node.exe","\""+Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"程序文件\meter.cjs")+"\"") {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
                    StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true};
                info.EnvironmentVariables.Remove("NODE_OPTIONS");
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
                            statusDot.Background=ColorOf("#FFBA78");
                            status.Text="读取失败，请检查日志权限后刷新";
                            return;
                        }
                        report=data;
                        lastUpdate=Now;
                        DisplayReport();
                    }));
                };
                proc.BeginOutputReadLine();proc.BeginErrorReadLine();
            }
            started=DateTime.UtcNow;busy=true;
            statusDot.Background=ColorOf("#78B7FF");
            status.Text="正在扫描本地日志…";
            worker.StandardInput.WriteLine("scan");worker.StandardInput.Flush();
        } catch(Exception err) {
            busy=false;
            statusDot.Background=ColorOf("#FFBA78");
            status.Text="读取失败  ·  "+err.Message;
        }
    }

    static readonly string[] keys={"C","A","W","D","Q","L"};
    static readonly string[] names={"Codex","Antigravity","WorkBuddy","DeepSeek Harness","Qoder","Claude Code"};
    static readonly string[] accents={mint,purple,"#FFBA78","#78B7FF","#F4DB78","#F293AE"};
    int filter=-1;
    static string Price(Totals t,Func<double,string> money) {
        if(t.total==0)return "—";
        return t.missing==t.total?"未定价":money(t.cost)+(t.missing>0?" *":"");
    }
    object PlatformTooltip(int index,Totals t,double share,bool counted) {
        var tip=new StackPanel{MinWidth=190};
        var head=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,6)};
        var dot=Dot(accents[index],8);dot.Margin=new Thickness(0,0,7,0);
        head.Children.Add(dot);
        head.Children.Add(Text(names[index],13,ink,true));
        tip.Children.Add(head);
        Action<string,string> row=(k,v)=>{
            var g=Columns(1,0);g.Margin=new Thickness(0,2,0,2);
            Put(g,0,Text(k,11.5,muted));
            var val=NumText(v,11.5,ink,true);val.Margin=new Thickness(16,0,0,0);
            Put(g,1,val);
            tip.Children.Add(g);
        };
        row("扫描日志",report.files[keys[index]]+" 份");
        if(counted) {
            row("非缓存输入",N(t.raw));
            row("缓存读取",N(t.hit));
            row("输出 Token",N(t.output));
            if(t.missing>0)row("未定价",N(t.missing));
            if(share>0)row("当前占比",share.ToString("P1"));
        } else if(t.calls>0) {
            row("响应次数",N(t.calls)+" 次");
        }
        var hint=Text(filter==index?"点击恢复已选平台":"点击单独筛选此平台",11,mint);
        hint.Margin=new Thickness(0,6,0,0);
        tip.Children.Add(hint);
        return tip;
    }
    Border Platform(int index,Totals t,long grandTotal,bool onlyCalls) {
        string label=names[index], accent=accents[index];
        bool counted=t.total>0;
        bool noUsage=!counted && t.calls>0;
        bool selected=filter==index;
        double share=grandTotal>0?(onlyCalls?(double)t.calls/grandTotal:(double)t.total/grandTotal):0;

        var body=new StackPanel();
        var title=Columns(0,1,0);
        var dot=Dot(accent,8);dot.Margin=new Thickness(0,0,8,0);
        Put(title,0,dot);
        Put(title,1,Text(label,13.5,ink,true));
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
        frame.ToolTip=PlatformTooltip(index,t,share,counted);
        ToolTipService.SetInitialShowDelay(frame,180);
        frame.MouseLeftButtonUp+=(s,e)=>{filter=filter==index?-1:index;DisplayReport();};
        frame.MouseEnter+=(s,e)=>{frame.BorderBrush=ColorOf(accent);if(!selected)frame.Background=Grad("#1D2A3D","#151F2E");};
        frame.MouseLeave+=(s,e)=>{
            frame.BorderBrush=selected?ColorOf(accent):Grad("#33445E","#1E2A3C");
            if(!selected)frame.Background=Grad("#182232","#121A27");
        };
        return frame;
    }
    bool OnlyQoder() {return filter==4 || (filter<0 && visible.SetEquals(new[]{"Q"}));}
    object ChartTooltip(string title,double[] vals,double total,bool responses,bool money) {
        var tip=new StackPanel{MinWidth=170};
        var head=Text(title,12.5,ink,true);head.Margin=new Thickness(0,0,0,6);
        tip.Children.Add(head);
        Func<double,string> fmt=x=>money?Money(x):N((long)x)+(responses?" 次":"");
        for(int k=0;k<keys.Length;k++) {
            if(vals[k]<=0)continue;
            var g=Columns(0,1,0);g.Margin=new Thickness(0,2,0,2);
            var dot=Dot(accents[k],7);dot.Margin=new Thickness(0,0,7,0);
            Put(g,0,dot);
            Put(g,1,Text(names[k],11.5,muted));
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
    Border Chart(List<Row> rows,DateTime from,DateTime today) {
        var box=new StackPanel();
        var top=Columns(0,0,1,0);
        bool monthly=scope==4 && selectedMode==2;
        bool hourly=scope==0 || (scope==4 && !monthly && (selectedMode==0 || (selectedMode==3 && from==today)));
        int days=(today-from).Days+1;
        int span=Math.Max(1,(int)Math.Ceiling(days/40.0));
        int count=monthly?today.Month:(hourly?24:(days+span-1)/span);
        bool responses=OnlyQoder() && !rows.Any(r=>r.total>0);
        bool money=chartMoney && !responses;

        var data=new double[count,keys.Length];
        foreach(var r in rows) {
            var time=DateTime.ParseExact(r.hour,"yyyy-MM-dd'T'HH",System.Globalization.CultureInfo.InvariantCulture);
            int i=monthly?time.Month-1:hourly?time.Hour:(time.Date-from).Days/span;
            if(i>=0 && i<count) data[i,Array.IndexOf(keys,r.platform)]+=responses?r.calls:money?r.cost:r.total;
        }
        Func<int,double> sumAt=i=>Enumerable.Range(0,keys.Length).Sum(k=>data[i,k]);
        double peak=Enumerable.Range(0,count).Max(sumAt);

        Put(top,0,Text(monthly?"每月趋势":hourly?"每小时用量":(span==1?"每日趋势":span+" 天汇总趋势"),15.5,ink,true));
        var peakBadge=Pill("峰值 "+(money?Money(peak):Compact(peak,false,"")+(responses?" 次":" Token")),"#121C2A",muted,"#26364D",11);
        peakBadge.Margin=new Thickness(10,0,0,0);
        Put(top,1,peakBadge);

        var legend=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,14,0)};
        for(int k=0;k<keys.Length;k++) {
            if(!visible.Contains(keys[k]) || (filter>=0 && filter!=k))continue;
            if(!responses && !rows.Any(r=>r.platform==keys[k] && r.total>0))continue;
            var item=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(10,0,0,0)};
            var dot=Dot(accents[k],7);dot.Margin=new Thickness(0,0,5,0);
            item.Children.Add(dot);
            item.Children.Add(Text(names[k],11,muted));
            legend.Children.Add(item);
        }
        Put(top,2,legend);

        if(responses) {
            Put(top,3,Pill("模型响应次数","#121C2A",muted,"#26364D",11));
        } else {
            var segGrid=new StackPanel{Orientation=Orientation.Horizontal};
            Func<string,bool,Action,Button> segBtn=(lbl,active,act)=>{
                var b=Tile(lbl,act,false,active?"#273951":"Transparent",active?ink:muted,6);
                b.Height=26;b.Padding=new Thickness(11,0,11,0);b.FontSize=11.5;
                b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
                if(active){b.BorderBrush=ColorOf("#3D5473");b.BorderThickness=new Thickness(1);}
                return b;
            };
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
            Put(top,3,seg);
        }
        box.Children.Add(top);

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
            var colVals=new double[keys.Length];
            for(int k=0;k<keys.Length;k++) colVals[k]=data[i,k];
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
            for(int k=keys.Length-1;k>=0;k--) {
                if(data[i,k]>0){topK=k;break;}
            }
            for(int k=keys.Length-1;k>=0;k--) {
                if(data[i,k]<=0)continue;
                double h=peak>0?Math.Max(2,data[i,k]*124/peak):0;
                bool isTop=k==topK;
                var segBar=new Border{
                    Background=ColorOf(accents[k]),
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

        statusDot.Background=ColorOf(report.errors==0?mint:"#FFBA78");
        status.Text=String.Format("已同步 · 北京时间 {0:MM-dd HH:mm:ss}  ·  {1} 份日志",lastUpdate,visible.Sum(k=>report.files[k]));
        statusRight.Text=report.errors==0?"读取正常  ·  每 30 秒刷新":report.errors+" 项读取异常  ·  每 30 秒刷新";
        statusRight.Foreground=ColorOf(report.errors==0?"#7C8B9E":"#FFBA78");

        var earliest=included.Count==0?today:DateTime.ParseExact(included.Min(r=>r.hour).Substring(0,10),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        DateTime from,through;
        Period(today,earliest,out from,out through);
        string range=from==through?from.ToString("yyyy/MM/dd"):from.ToString("yyyy/MM/dd")+" – "+through.ToString(from.Year==through.Year?"MM/dd":"yyyy/MM/dd");
        var start=from.ToString("yyyy-MM-dd");var end=through.AddDays(1).ToString("yyyy-MM-dd");
        var rows=included.Where(r=>string.CompareOrdinal(r.hour,start)>=0 && string.CompareOrdinal(r.hour,end)<0).ToList();
        var full=rows;
        if(filter>=0) rows=full.Where(r=>r.platform==keys[filter]).ToList();
        var all=new Totals(rows);
        var fullTotals=new Totals(full);
        bool onlyCalls=OnlyQoder() && all.total==0;

        // Hero 汇总卡片
        var heroGrid=new Grid();
        var glowBrush=new RadialGradientBrush((Color)ColorConverter.ConvertFromString("#2459E1C0"),(Color)ColorConverter.ConvertFromString("#0059E1C0"));
        glowBrush.GradientOrigin=new Point(0.08,0.12);
        glowBrush.Center=new Point(0.08,0.12);
        glowBrush.RadiusX=0.55;glowBrush.RadiusY=0.95;
        glowBrush.Freeze();
        heroGrid.Children.Add(new Border{Background=glowBrush,CornerRadius=new CornerRadius(15),IsHitTestVisible=false});

        var sum=Columns(1.65,0,1.15,0,.95);
        sum.Margin=new Thickness(22,19,22,19);

        // 列 1: 总量
        var c1=new StackPanel();
        var c1Top=new StackPanel{Orientation=Orientation.Horizontal};
        c1Top.Children.Add(Text(onlyCalls?"响应次数":filter>=0?names[filter]+" 用量":"总 Token",12.5,muted,true));
        var rangePill=Pill(range,"#121C2A","#9BA8BE","#27374D",10.5);
        rangePill.Margin=new Thickness(8,0,0,0);
        c1Top.Children.Add(rangePill);
        if(filter>=0) {
            var clearBtn=Pill("筛选中 · 恢复 ×","#18383C",mint,"#2E6C64",10.5);
            clearBtn.Margin=new Thickness(6,0,0,0);
            clearBtn.Cursor=System.Windows.Input.Cursors.Hand;
            clearBtn.MouseLeftButtonUp+=(s,e)=>{filter=-1;DisplayReport();};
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
        c2Val.Margin=new Thickness(0,6,0,6);
        c2.Children.Add(c2Val);
        string c2Sub=cny?"汇率 "+RateLabel():"按标准 API 单价估算";
        c2.Children.Add(Text(c2Sub,11.5,muted));
        Put(sum,2,c2);

        Put(sum,3,new Border{Width=1,Background=ColorOf("#253449"),Margin=new Thickness(18,4,18,4)});

        // 列 3: 未定价
        var c3=new StackPanel();
        c3.Children.Add(Text("未定价 Token",12.5,muted,true));
        var c3Val=NumText(onlyCalls?"—":N(all.missing),27,all.missing>0?ink:muted,true);
        c3Val.Margin=new Thickness(0,6,0,6);
        c3.Children.Add(c3Val);
        string c3Sub=onlyCalls?"仅统计响应次数":all.missing>0?"含未录入单价模型  ·  共 "+N(all.calls)+" 次调用":"共 "+N(all.calls)+" 次模型调用";
        c3.Children.Add(Text(c3Sub,11.5,muted));
        Put(sum,4,c3);

        heroGrid.Children.Add(sum);
        AddBlock(GlassCard(heroGrid,0,16,true));

        // 平台卡片网格
        bool fullOnlyCalls=OnlyQoder() && fullTotals.total==0;
        long grandTotal=fullOnlyCalls?fullTotals.calls:fullTotals.total;
        var platforms=new System.Windows.Controls.Primitives.UniformGrid {Columns=visible.Count==4?2:Math.Min(3,visible.Count)};
        for(int index=0;index<keys.Length;index++)
            if(visible.Contains(keys[index])) platforms.Children.Add(Platform(index,new Totals(full.Where(r=>r.platform==keys[index])),grandTotal,fullOnlyCalls));
        platforms.Margin=new Thickness(-5,-5,-5,9);content.Children.Add(platforms);

        // 趋势图
        AddBlock(Chart(rows,from,through));

        // 模型明细表
        var table=new StackPanel();
        var tableHead=Columns(1,0);
        Put(tableHead,0,Text("模型明细",15.5,ink,true));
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
            int pIndex=Array.IndexOf(keys,item.Platform);
            string accent=accents[pIndex];
            string pName=names[pIndex];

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
            var mName=Text(name=="unknown"?"未记录模型":name,12.5,ink,true);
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
                    var missPill=Pill("未定价","#2B2318","#FFBA78","#463823",10.5);
                    missPill.HorizontalAlignment=HorizontalAlignment.Right;
                    Put(rowGrid,6,missPill);
                } else {
                    var cCost=NumText(Money(t.cost),12.5,ink,true);cCost.TextAlignment=TextAlignment.Right;Put(rowGrid,6,cCost);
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
        string exeName=Path.GetFileName(typeof(Meter).Assembly.Location);
        string mutexName=string.Equals(exeName,"双平台用量监控.exe",StringComparison.OrdinalIgnoreCase)
            ?"Local\\DualUsage_Taoyiduan_V1"
            :"Local\\DualUsage_Taoyiduan_Preview_V1";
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
