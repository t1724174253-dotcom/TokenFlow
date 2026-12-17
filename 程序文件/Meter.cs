using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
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
    public string Rate { get {return raw+hit==0?"—":((double)hit/(raw+hit)).ToString("P1");} }
}
partial class Meter : Window {
    const string mint="#59E1C0", purple="#B4A0FF", ink="#F2F5F9", muted="#A5B1C5", card="#192332", bg="#101722";
    readonly StackPanel content=new StackPanel();
    readonly TextBlock status=Text("",12,muted);

    readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
    readonly DispatcherTimer timer=new DispatcherTimer();
    Process worker;
    Report report;
    int scope=3;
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
    static Button Btn(string title,Action action) {
        var b=new Button {Content=title,Background=ColorOf("#273447"),Foreground=ColorOf(ink),
            BorderThickness=new Thickness(0),Padding=new Thickness(13,7,13,7),FontSize=13,
            Margin=new Thickness(4,0,0,0),Cursor=System.Windows.Input.Cursors.Hand};
        b.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border CornerRadius='7' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Opacity' Value='0.75'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        b.Click+=(s,e)=>action();return b;
    }
    static string N(long n) {return n.ToString("N0");}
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
        shade.Visibility=Visibility.Visible;
        shell.Children[0].IsEnabled=false;
        sheet.Children.Clear();
        var title=Columns(1,0);
        Put(title,0,Text("显示平台",19,ink,true));
        var cancel=Tile("×",ClosePicker,false,"Transparent",muted);
        cancel.Width=32;cancel.FontSize=20;
        Put(title,1,cancel);
        sheet.Children.Add(title);
        var help=Text("首页、图表、费用和托盘用量只统计勾选的平台。",13,muted);
        help.Margin=new Thickness(0,4,0,14);
        sheet.Children.Add(help);
        var buttons=new List<Button>();
        var summary=Text("",12,muted);
        var save=Tile("保存",()=>SavePlatforms(chosen),true);
        save.Width=84;save.Height=35;
        var toggle=Tile("全选",()=>{},false,"Transparent",mint);
        toggle.Width=78;
        Action update=()=>{
            for(int i=0;i<buttons.Count;i++) {
                bool on=chosen.Contains(keys[i]);
                var row=Columns(0,1,0);
                row.Width=366;
                var dot=Text("●",13,accents[i]);
                dot.Margin=new Thickness(10,0,12,0);
                Put(row,0,dot);Put(row,1,Text(names[i],14,on?ink:muted,true));
                var check=Text(on?"✓":"",13,bg,true);
                check.HorizontalAlignment=HorizontalAlignment.Center;
                var mark=Box(check,on?mint:"#2C3A4E",0);
                mark.Width=mark.Height=19;
                mark.CornerRadius=new CornerRadius(5);
                mark.Margin=new Thickness(0,0,10,0);
                mark.BorderBrush=ColorOf(on?mint:"#677992");mark.BorderThickness=new Thickness(1);
                Put(row,2,mark);buttons[i].Content=row;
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
            },false,"#223045");
            b.Height=40;b.Margin=new Thickness(0,0,0,6);
            System.Windows.Automation.AutomationProperties.SetName(b,names[i]);
            buttons.Add(b);sheet.Children.Add(b);
        }
        toggle.Click+=(s,e)=>{
            if(chosen.Count==keys.Length)chosen.Clear();
            else chosen.UnionWith(keys);
            update();
        };
        var foot=Columns(1,0,0);
        foot.Margin=new Thickness(0,10,0,0);
        Put(foot,0,summary);Put(foot,1,toggle);Put(foot,2,save);
        sheet.Children.Add(foot);
        update();cancel.Focus();
    }
    void ShowMain() {Show(); WindowState=WindowState.Normal;Activate();RefreshData();}
    void ExitApp() {quit=true;Close();}
    public Meter() {
        Title="TokenFlow";
        Background=ColorOf(bg);FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        Width=Math.Min(1120,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(870,SystemParameters.WorkArea.Height-28);
        MinWidth=800;MinHeight=540;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var dock=new DockPanel {Margin=new Thickness(24,18,24,12)};
        Content=shell;
        var head=Columns(1,0,0,0,0);
        head.Margin=new Thickness(0,0,0,14);DockPanel.SetDock(head,Dock.Top);dock.Children.Add(head);
        SetupPicker(dock);
        SetupMenus(head);SetupHeader(head);LoadPlatforms();
        status.Margin=new Thickness(0,10,0,0);DockPanel.SetDock(status,Dock.Bottom);dock.Children.Add(status);
        dock.Children.Add(MakeViewer());        LoadRate();
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开用量面板",null,(s,e)=>ShowMain());
        menu.Items.Add("立即刷新",null,(s,e)=>{FetchRate(true);RefreshData();});
        menu.Items.Add("退出监控",null,(s,e)=>ExitApp());
        tray.Icon=trayIcon;
        tray.Text="TokenFlow";tray.ContextMenuStrip=menu;
        tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left) ShowMain();};
        timer.Interval=TimeSpan.FromSeconds(30);timer.Tick+=(s,e)=>RefreshData();
        Loaded+=(s,e)=>{tray.Visible=true;timer.Start();RefreshData();};
        Closing+=(s,e)=>{if(!quit){e.Cancel=true;Hide();}};
        Closed+=(s,e)=>{timer.Stop();tray.Visible=false;tray.Dispose();trayIcon.Dispose();StopWorker();};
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
        var dialog=new Window {Title="计价设置",Owner=this,Width=510,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=ColorOf(bg),FontFamily=FontFamily};
        var body=new StackPanel {Margin=new Thickness(22)};dialog.Content=body;
        var top=Columns(1,0);
        Put(top,0,Text("美元兑人民币  ·  自动更新",16,ink,true));
        Put(top,1,Btn("更新汇率",()=>FetchRate(true)));
        body.Children.Add(top);
        rateInfo=Text("",15,mint,true);
        rateInfo.Margin=new Thickness(0,10,0,6);
        body.Children.Add(rateInfo);ShowRate();
        body.Children.Add(Text("新浪财经 · 在岸人民币 · 北京时间 · 每 5 分钟查询，行情可能延迟",12,muted));
        body.Children.Add(Text("所有日期按最新报价折算，断网时沿用上次报价。",12,muted));
        var note=Text("\n费用按标准 API 单价估算（美元 / 百万 Token），依次为普通输入、缓存读取、输出。\n\nGPT-6.3 / 6.2 Astra     8 / 0.4 / 40\nGPT-6.2 Sol                  2 / 0.1 / 10\nGemini 4 Hydrogen     1.5 / 0.075 / 7.5\nGemini 4 Neon             3 / 0.15 / 15\nGemini 4 Carbon          4 / 0.2 / 20\nDeepSeek Flash           0.15 / 0.003 / 0.6\nDeepSeek V4 Pro         0.66 / 0.022 / 1.98\nDeepSeek 北京时间周一至周五 9–12、14–18 时按两倍计。\n\n含 GPT 长上下文加价，按 30 分钟缓存写入估算。自动审核不计费。未定价模型只统计用量，工具费及订阅费另计。",13,muted);
        note.TextWrapping=TextWrapping.Wrap;note.LineHeight=19;body.Children.Add(note);
        dialog.ShowDialog();rateInfo=null;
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
                        if(data==null){status.Text="读取失败，请检查日志权限后刷新。";return;}
                        report=data;
                        lastUpdate=Now;
                        DisplayReport();
                    }));
                };
                proc.BeginOutputReadLine();proc.BeginErrorReadLine();
            }
            started=DateTime.UtcNow;busy=true;status.Text="正在读取本地用量…";
            worker.StandardInput.WriteLine("scan");worker.StandardInput.Flush();
        } catch(Exception err) {busy=false;status.Text="读取失败  ·  "+err.Message;}
    }

    static readonly string[] keys={"C","A","W","D","Q","L"};
    static readonly string[] names={"Codex","Antigravity","WorkBuddy","DeepSeek Harness","Qoder","Claude Code"};
    static readonly string[] accents={mint,purple,"#FFBA78","#78B7FF","#F4DB78","#F293AE"};
    int filter=-1;
    static string Price(Totals t,Func<double,string> money) {
        if(t.total==0)return "—";
        return t.missing==t.total?"未定价":money(t.cost)+(t.missing>0?" *":"");
    }
    Border Platform(int index,Totals t) {
        string label=names[index], accent=accents[index];
        bool counted=t.total>0;
        bool noUsage=!counted && t.calls>0;
        var body=new StackPanel();
        var title=Columns(1,0);
        Put(title,0,Text("●  "+label,14,accent,true));
        Put(title,1,Text(Price(t,Money),13,ink,true));
        body.Children.Add(title);
        string amount=counted?N(t.total):noUsage?N(t.calls)+" 次响应":"暂无记录";
        var number=Text(amount,21,ink,true);
        number.Margin=new Thickness(0,4,0,3);
        body.Children.Add(number);
        string caption=counted?"缓存命中  "+t.Rate+"    /    输出  "+N(t.output):
            noUsage?"日志未提供有效 Token 数":"所选时段无用量数据";
        body.Children.Add(Text(caption,11,muted));
        var frame=Box(body,filter==index?"#24374A":card,13);
        frame.BorderThickness=new Thickness(1);
        frame.BorderBrush=ColorOf(filter==index?accent:"#283548");
        frame.Margin=new Thickness(4);
        frame.Cursor=System.Windows.Input.Cursors.Hand;
        frame.ToolTip=label+"  ·  "+report.files[keys[index]]+" 份日志"+
            (counted?"\n非缓存输入  "+N(t.raw)+"\n缓存读取  "+N(t.hit)+"\n未定价  "+N(t.missing):"")+
            (filter==index?"\n点击恢复已选平台":"\n点击单独查看");
        frame.MouseLeftButtonUp+=(s,e)=>{filter=filter==index?-1:index;DisplayReport();};
        frame.MouseEnter+=(s,e)=>frame.BorderBrush=ColorOf(accent);
        frame.MouseLeave+=(s,e)=>frame.BorderBrush=ColorOf(filter==index?accent:"#283548");
        return frame;
    }
    bool OnlyQoder() {return filter==4 || (filter<0 && visible.SetEquals(new[]{"Q"}));}
    Border Chart(List<Row> rows,DateTime from,DateTime today) {
        var box=new StackPanel();var top=Columns(1,0,0);
        bool monthly=scope==4 && selectedMode==2;
        bool hourly=scope==0 || (scope==4 && !monthly && (selectedMode==0 || (selectedMode==3 && from==today)));
        int days=(today-from).Days+1;
        int span=Math.Max(1,(int)Math.Ceiling(days/40.0));
        int count=monthly?today.Month:(hourly?24:(days+span-1)/span);
        Put(top,0,Text(monthly?"每月趋势":hourly?"每小时用量":(span==1?"每日趋势":span+" 天汇总趋势"),16,ink,true));
        bool responses=OnlyQoder() && !rows.Any(r=>r.total>0);
        bool money=chartMoney && !responses;
        var legend=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,16,0)};
        for(int k=0;k<keys.Length;k++) {
            if(!visible.Contains(keys[k]) || (filter>=0 && filter!=k))continue;
            if(!responses && !rows.Any(r=>r.platform==keys[k] && r.total>0))continue;
            legend.Children.Add(Text("● "+names[k]+"   ",11,accents[k]));
        }
        Put(top,1,legend);
        if(responses)Put(top,2,Text("模型响应次数",13,muted));
        else Put(top,2,Btn(money?"API 费用  ⇄":"Token  ⇄",()=>{chartMoney=!chartMoney;DisplayReport();}));
        box.Children.Add(top);
        var data=new double[count,keys.Length];
        foreach(var r in rows) {
            var time=DateTime.ParseExact(r.hour,"yyyy-MM-dd'T'HH",System.Globalization.CultureInfo.InvariantCulture);
            int i=monthly?time.Month-1:hourly?time.Hour:(time.Date-from).Days/span;
            if(i>=0 && i<count) data[i,Array.IndexOf(keys,r.platform)]+=responses?r.calls:money?r.cost:r.total;
        }
        Func<int,double> sumAt=i=>Enumerable.Range(0,keys.Length).Sum(k=>data[i,k]);
        double peak=Enumerable.Range(0,count).Max(sumAt);
        var plot=new Grid {Margin=new Thickness(0,10,0,0)};
        int stride=monthly?1:Math.Max(1,(int)Math.Ceiling(count/10.0));
        for(int i=0;i<count;i++) {
            plot.ColumnDefinitions.Add(new ColumnDefinition());
            var col=new StackPanel {Background=Brushes.Transparent};
            var date=from.AddDays(hourly?0:i*span);
            string label=hourly?i.ToString("00")+"时":date.ToString("MM/dd");
            string title=monthly?from.AddMonths(i).ToString("yyyy 年 M 月"):hourly?label:date.ToString("yyyy/MM/dd")+(span>1?" – "+from.AddDays(Math.Min(days-1,(i+1)*span-1)).ToString("MM/dd"):"");
            Func<double,string> fmt=x=>money?Money(x):N((long)x);
            col.ToolTip=title+String.Concat(Enumerable.Range(0,keys.Length).Where(k=>data[i,k]>0)
                .Select(k=>"\n"+names[k]+"   "+fmt(data[i,k])))+"\n合计   "+fmt(sumAt(i));
            ToolTipService.SetInitialShowDelay(col,80);
            var holder=new Grid {Height=116,Margin=new Thickness(2,0,2,2),MaxWidth=56};
            var stack=new StackPanel {VerticalAlignment=VerticalAlignment.Bottom};
            for(int k=keys.Length-1;k>=0;k--) {
                stack.Children.Add(new Border{Background=ColorOf(accents[k]),Height=peak>0?data[i,k]*110/peak:0,
                    CornerRadius=new CornerRadius(2)});
            }
            holder.Children.Add(stack);holder.Children.Add(new Border {Height=1,Background=ColorOf("#445065"),VerticalAlignment=VerticalAlignment.Bottom});
            col.Children.Add(holder);
            Put(plot,i,col);
        }
        box.Children.Add(plot);
        var axis=new Grid {Height=20};
        for(int i=0;i<count;i+=stride) {
            axis.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Min(stride,count-i),GridUnitType.Star)});
            var tick=Text(monthly?(i+1)+"月":hourly?i.ToString("00")+"时":from.AddDays(i*span).ToString("MM/dd"),11,muted);
            if(stride==1) tick.HorizontalAlignment=HorizontalAlignment.Center;
            if(count-i>=stride || count<12) Put(axis,i/stride,tick);
        }
        box.Children.Add(axis);
        var footer=Text("峰值  "+(money?Money(peak):N((long)peak)+(responses?" 次":" Token"))+"     ·     悬停查看明细",11,muted);
        box.Children.Add(footer);
        return Box(box,card,15);
    }
    void AddBlock(FrameworkElement el) {el.Margin=new Thickness(0,0,0,12);content.Children.Add(el);}
    void DisplayReport() {
        UpdatePeriod();if(report==null)return;
        double scroll=((ScrollViewer)content.Parent).VerticalOffset;
        content.Children.Clear();
        var today=Now.Date;
        var included=report.rows.Where(r=>visible.Contains(r.platform)).ToList();
        status.Text=String.Format("北京时间 {0:MM-dd HH:mm:ss}    ·    每 30 秒刷新    ·    已选平台 {1} 份日志    ·    {2}    ·    单击卡片查看明细，再次点击恢复汇总",lastUpdate,visible.Sum(k=>report.files[k]),report.errors==0?"读取正常":report.errors+" 项读取异常");
        var earliest=included.Count==0?today:DateTime.ParseExact(included.Min(r=>r.hour).Substring(0,10),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        DateTime from,through;
        Period(today,earliest,out from,out through);
        string range=from==through?from.ToString("yyyy/MM/dd"):from.ToString("yyyy/MM/dd")+" – "+through.ToString(from.Year==through.Year?"MM/dd":"yyyy/MM/dd");
        var start=from.ToString("yyyy-MM-dd");var end=through.AddDays(1).ToString("yyyy-MM-dd");
        var rows=included.Where(r=>string.CompareOrdinal(r.hour,start)>=0 && string.CompareOrdinal(r.hour,end)<0).ToList();
        var full=rows;
        if(filter>=0) rows=full.Where(r=>r.platform==keys[filter]).ToList();
        var all=new Totals(rows);
        bool onlyCalls=OnlyQoder() && all.total==0;
        var sum=Columns(1.6,1,1);
        string[] labels={(onlyCalls?"响应次数":filter>=0?names[filter]:"总 Token")+"  ·  "+range,"API 等价费用"+(cny?"  ·  ¥ "+RateLabel():"  ·  USD"),"未定价 Token"};
        string[] values={onlyCalls?N(all.calls):N(all.total),Price(all,Money),onlyCalls?"—":N(all.missing)};
        for(int i=0;i<3;i++) {
            var part=new StackPanel();
            part.Children.Add(Text(labels[i],12,muted));part.Children.Add(Text(values[i],25,i==1?mint:ink,true));
            Put(sum,i,part);
        }
        AddBlock(Box(sum,"#202E41",16));
        var platforms=new System.Windows.Controls.Primitives.UniformGrid {Columns=visible.Count==4?2:Math.Min(3,visible.Count)};
        for(int index=0;index<keys.Length;index++)
            if(visible.Contains(keys[index])) platforms.Children.Add(Platform(index,new Totals(full.Where(r=>r.platform==keys[index]))));
        platforms.Margin=new Thickness(-4,-4,-4,8);content.Children.Add(platforms);
        AddBlock(Chart(rows,from,through));
        var table=new StackPanel();
        table.Children.Add(Text("模型明细",16,ink,true));
        Action<string[],string> line=(vals,color)=>{
            var grid=Columns(2.2,1.1,1.1,1.1,.9,.8,.9);
            grid.Margin=new Thickness(0,9,0,0);
            for(int col=0;col<vals.Length;col++) {
                var cell=Text(vals[col],12,col==0?color:(color==muted?muted:ink));
                cell.ToolTip=vals[col];cell.TextAlignment=col==0?TextAlignment.Left:TextAlignment.Right;
                Put(grid,col,cell);
            }
            table.Children.Add(grid);
        };
        line(new[]{"平台 / 模型",onlyCalls?"响应次数":"总 Token","非缓存输入","缓存读取","输出","命中率","估算费用"},muted);
        foreach(var g in rows.GroupBy(r=>new {r.platform,r.model}).OrderByDescending(g=>g.Sum(x=>x.total))) {
            var t=new Totals(g);string name=g.Key.model;
            string price=name=="codex-auto-review"?"免费":t.missing>0?"未定价":Money(t.cost);
            int index=Array.IndexOf(keys,g.Key.platform);
            string label=names[index]+" / "+(name=="unknown"?"未记录模型":name);
            if(t.total==0)line(new[]{label,N(t.calls)+" 次","—","—","—","—","—"},accents[index]);
            else line(new[]{label,N(t.total),N(t.raw),N(t.hit),N(t.output),t.Rate,price},accents[index]);
        }
        if(rows.Count==0)table.Children.Add(Text("该时段暂无用量记录。",14,muted));
        AddBlock(Box(table));
        content.Children.Add(Text("* 费用仅含已定价用量。"+(rows.Any(r=>r.platform=="Q" && r.total==0)?"Qoder 无有效 Token 时仅展示响应次数。":"")+
            (rows.Any(r=>r.model.StartsWith("deepseek-"))?"DeepSeek 按当前工作日峰谷价估算，未扣除节假日。":""),12,muted));
        var day=new Totals(included.Where(r=>r.hour.StartsWith(today.ToString("yyyy-MM-dd"))));
        tray.Text=visible.Count==1 && visible.Contains("Q") && day.total==0
            ?"今日  "+N(day.calls)+" 次响应"
            :"今日  "+N(day.total)+" Token\nAPI 估算  "+Price(day,Money);
        ((ScrollViewer)content.Parent).ScrollToVerticalOffset(scroll);
    }
    [STAThread]
    static void Main() {
        bool first;
        using(var mutex=new System.Threading.Mutex(true,"Local\\DualUsage_Taoyiduan_V1",out first)) {
            if(!first){Forms.MessageBox.Show("监控已运行，单击系统托盘中的柱状图图标即可打开。");return;}
            var app=new Application();
            app.Run(new Meter());
        }
    }
}
