using System;
using System.Runtime.InteropServices;
using DrawIcon=System.Drawing.Icon;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shell;

partial class Meter {
    readonly Border windowFrame=new Border {BorderThickness=new Thickness(1)};
    bool dwmRounded;
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int attrValue,int attrSize);
    static Brush Grad(string top,string bottom,bool diagonal=false) {
        var c1=(Color)ColorConverter.ConvertFromString(top);
        var c2=(Color)ColorConverter.ConvertFromString(bottom);
        var b=new LinearGradientBrush(c1,c2,new Point(0,0),diagonal?new Point(1,1):new Point(0,1));
        b.Freeze();
        return b;
    }
    static Border GlassCard(UIElement child,int padding=18,int radius=14,bool hero=false) {
        var b=new Border {
            Background=hero?Grad("#1B2A3E","#121B2A",true):Grad("#182232","#121A27"),
            BorderBrush=hero?Grad("#465D7C","#223146"):Grad("#3A4D68","#1E2A3C"),
            BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(radius),
            Padding=new Thickness(padding),
            Child=child
        };
        return b;
    }
    static Border Pill(string text,string bgHex,string fgHex,string borderHex=null,double fontSize=11) {
        var tb=Text(text,fontSize,fgHex,true);
        tb.HorizontalAlignment=HorizontalAlignment.Center;
        var b=new Border {
            Background=ColorOf(bgHex),
            CornerRadius=new CornerRadius(6),
            Padding=new Thickness(7,2,7,2),
            VerticalAlignment=VerticalAlignment.Center,
            Child=tb
        };
        if(borderHex!=null) {
            b.BorderBrush=ColorOf(borderHex);
            b.BorderThickness=new Thickness(1);
        }
        return b;
    }
    static void AnimateIn(UIElement el,double fromY=6,int ms=140) {
        var tt=new TranslateTransform(0,fromY);
        el.RenderTransform=tt;
        el.Opacity=0;
        var dur=new Duration(TimeSpan.FromMilliseconds(ms));
        var ease=new QuadraticEase {EasingMode=EasingMode.EaseOut};
        var fade=new DoubleAnimation(0,1,dur) {EasingFunction=ease};
        var slide=new DoubleAnimation(fromY,0,dur) {EasingFunction=ease};
        el.BeginAnimation(UIElement.OpacityProperty,fade);
        tt.BeginAnimation(TranslateTransform.YProperty,slide);
    }
    void SetupTheme() {
        Background=ColorOf("#0A0E16");
        windowFrame.Background=Grad("#0F1623","#0A0E16");
        windowFrame.BorderBrush=ColorOf("#2B384C");
        Resources[typeof(ToolTip)]=System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToolTip'>
 <Setter Property='OverridesDefaultStyle' Value='True'/>
 <Setter Property='HasDropShadow' Value='False'/>
 <Setter Property='Background' Value='#F2161F2D'/>
 <Setter Property='BorderBrush' Value='#425570'/>
 <Setter Property='BorderThickness' Value='1'/>
 <Setter Property='Foreground' Value='#CBD5E3'/>
 <Setter Property='FontFamily' Value='Noto Sans SC, Segoe UI, Microsoft YaHei'/>
 <Setter Property='FontSize' Value='12'/>
 <Setter Property='Padding' Value='12,9'/>
 <Setter Property='Template'>
  <Setter.Value>
   <ControlTemplate TargetType='ToolTip'>
    <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='10' Padding='{TemplateBinding Padding}' Margin='8'>
     <Border.Effect><DropShadowEffect BlurRadius='18' ShadowDepth='4' Opacity='0.45' Color='#000000'/></Border.Effect>
     <ContentPresenter/>
    </Border>
   </ControlTemplate>
  </Setter.Value>
 </Setter>
</Style>");
    }
    Button WindowButton(string glyph,string hint,Action click) {
        var b=Tile(glyph,click,false,"Transparent","#B6C3D8",8);
        b.Width=34;b.Height=30;b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.FontSize=11;
        b.Margin=new Thickness(3,0,0,0);
        b.ToolTip=hint;
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        WindowChrome.SetIsHitTestVisibleInChrome(b,true);
        return b;
    }
    void SetupHeader(Grid head) {
        WindowChrome.SetWindowChrome(this,new WindowChrome {
            CaptionHeight=54, ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),
            CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false
        });
        SourceInitialized+=(s,e)=>{
            try {
                var hwnd=new System.Windows.Interop.WindowInteropHelper(this).Handle;
                int corner=2;
                if(DwmSetWindowAttribute(hwnd,33,ref corner,sizeof(int))==0) {
                    dwmRounded=true;
                    int border=0x004C382B;
                    DwmSetWindowAttribute(hwnd,34,ref border,sizeof(int));
                    windowFrame.BorderThickness=new Thickness(0);
                }
            } catch {}
        };
        var brand=new StackPanel {Orientation=Orientation.Horizontal,Height=34,VerticalAlignment=VerticalAlignment.Center};
        var logo=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(trayIcon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        brand.Children.Add(new Image{Source=logo,Height=26,Width=26,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center});
        brand.Children.Add(Text("TokenFlow",19,soft,true));
        Put(head,0,brand);
        Put(head,1,statusDots);
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        buttons.Children.Add(WindowButton("\uE921","最小化",()=>SystemCommands.MinimizeWindow(this)));
        var expand=WindowButton("\uE922","最大化",()=>{
            if(WindowState==WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        });
        StateChanged+=(s,e)=>{
            bool full=WindowState==WindowState.Maximized;
            windowFrame.BorderThickness=new Thickness((full||dwmRounded)?0:1);
            shell.Margin=full?SystemParameters.WindowResizeBorderThickness:new Thickness(0);
            expand.Content=full?"\uE923":"\uE922";
            expand.ToolTip=full?"还原":"最大化";
            System.Windows.Automation.AutomationProperties.SetName(expand,(string)expand.ToolTip);
        };
        buttons.Children.Add(expand);
        var close=WindowButton("\uE8BB","隐藏到托盘",Close);
        close.MouseEnter+=(s,e)=>{close.Background=ColorOf("#D9465C");close.Foreground=ColorOf("#FFFFFF");};
        close.MouseLeave+=(s,e)=>{close.Background=Brushes.Transparent;close.Foreground=ColorOf("#B6C3D8");};
        buttons.Children.Add(close);
        Put(head,6,buttons);
        foreach(UIElement item in head.Children)
            if(item!=brand) WindowChrome.SetIsHitTestVisibleInChrome(item,true);
    }
    readonly string[] presets={"今日","本周","本月","全部日期"};
    readonly StackPanel options=new StackPanel();
    Button settingsButton,owner;
    TextBlock periodLabel;
    Border flyout;
    void UpdatePeriod() {
        periodLabel.Text=scope<4?presets[scope]:
            selectedMode==0?selectedStart.ToString("yyyy/MM/dd"):
            selectedMode==1?selectedStart.ToString("yyyy 年 M 月"):
            selectedMode==2?selectedStart.ToString("yyyy 年"):
            selectedStart.ToString("yyyy/MM/dd")+" – "+selectedEnd.ToString("yyyy/MM/dd");
    }
    TextBlock Symbol(string glyph,double size,string color) {
        var label=Text(glyph,size,color);
        label.FontFamily=new FontFamily("Segoe MDL2 Assets");
        return label;
    }
    void RefreshMenuChrome() {
        if(custom!=null) custom.Background=owner==custom?ColorOf("#1F4A6E"):Brushes.Transparent;
        if(settingsButton!=null) settingsButton.Background=owner==settingsButton?ColorOf("#1F4A6E"):Brushes.Transparent;
    }
    Button MenuButton(string glyph,TextBlock label,Action open,string hint) {
        var b=Btn("",open,17);
        b.Margin=new Thickness(4,0,0,0);
        b.Height=34;
        b.Padding=new Thickness(12,0,14,0);
        b.Background=Brushes.Transparent;
        b.BorderThickness=new Thickness(0);
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(Symbol(glyph,14,mint));
        label.Margin=new Thickness(8,0,0,0);
        row.Children.Add(label);
        b.Content=row;
        b.MouseEnter+=(s,e)=>{if(owner!=b)b.Background=ColorOf("#232F42");};
        b.MouseLeave+=(s,e)=>RefreshMenuChrome();
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        return b;
    }
    void SetupMenus(Grid head) {
        periodLabel=Text("",13,soft,true);
        UpdatePeriod();
        custom=MenuButton("\uE787",periodLabel,()=>ToggleMenu(custom),"选择日期");
        settingsButton=MenuButton("\uE713",Text("设置",13,soft,true),()=>ToggleMenu(settingsButton),"设置");
        var refresh=Btn("",()=>{FetchRate(true);RefreshData();},17);
        refresh.Content=Symbol("\uE72C",14,"#AEBBD0");
        refresh.Width=34;refresh.Height=34;refresh.Padding=new Thickness(0);
        refresh.Margin=new Thickness(4,0,0,0);
        refresh.Background=Brushes.Transparent;
        refresh.BorderThickness=new Thickness(0);
        refresh.ToolTip="刷新用量和汇率";
        refresh.MouseEnter+=(s,e)=>refresh.Background=ColorOf("#232F42");
        refresh.MouseLeave+=(s,e)=>refresh.Background=Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(refresh,"刷新用量和汇率");
        Put(head,3,custom);Put(head,4,settingsButton);Put(head,5,refresh);
        flyout=new Border {
            Background=ColorOf("#F4172131"),
            BorderBrush=Grad("#445875","#26354B"),
            BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(12),
            Padding=new Thickness(6),
            HorizontalAlignment=HorizontalAlignment.Right,
            VerticalAlignment=VerticalAlignment.Top,
            Visibility=Visibility.Collapsed,
            Child=options,
            Effect=new DropShadowEffect{BlurRadius=28,ShadowDepth=10,Opacity=.45,Color=Colors.Black}
        };
        shell.Children.Add(flyout);
        PreviewMouseDown+=(s,e)=>{
            if(owner!=null && !flyout.IsMouseOver && !owner.IsMouseOver)DismissMenu();
        };
        PreviewKeyDown+=(s,e)=>{
            if(owner==null)return;
            if(e.Key==System.Windows.Input.Key.Escape){DismissMenu();e.Handled=true;}
            else if(e.Key==System.Windows.Input.Key.Down || e.Key==System.Windows.Input.Key.Up) {
                int index=options.Children.IndexOf(System.Windows.Input.Keyboard.FocusedElement as UIElement);
                int n=options.Children.Count;
                options.Children[(index+n+(e.Key==System.Windows.Input.Key.Down?1:-1))%n].Focus();
                e.Handled=true;
            }
        };
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(flyout,System.Windows.Input.KeyboardNavigationMode.Cycle);
        Deactivated+=(s,e)=>DismissMenu();
        SizeChanged+=(s,e)=>DismissMenu();
    }
    void DismissMenu() {
        if(owner==null)return;
        var previous=owner;owner=null;
        flyout.Visibility=Visibility.Collapsed;
        RefreshMenuChrome();
        previous.Focus();
    }
    void Option(string label,string hint,Action action,bool active=false) {
        var b=Tile("",()=>{DismissMenu();action();},false,active?"#1E3E44":"Transparent",soft,7);
        var row=Columns(1,0);
        row.Width=flyout.Width-34;
        Put(row,0,Text(label,13,active?mint:soft,active));
        Put(row,1,active?Symbol("\uE73E",13,mint):Text(hint,12,muted));
        b.Height=36;b.Margin=new Thickness(0,1,0,1);b.Content=row;
        System.Windows.Automation.AutomationProperties.SetName(b,label+" "+hint);
        options.Children.Add(b);
    }
    void ToggleMenu(Button target) {
        if(owner==target){DismissMenu();return;}
        DismissMenu();owner=target;
        RefreshMenuChrome();
        options.Children.Clear();
        bool dates=target==custom;
        flyout.Width=dates?192:248;
        if(dates) {
            for(int i=0;i<presets.Length;i++){
                int index=i;
                Option(presets[i],"",()=>{scope=index;DisplayReport();},scope==i);
            }
            Option("自选日期","›",OpenPicker,scope==4);
        } else {
            Option("显示平台",visible.Count+" / "+allPlatforms.Count+"    ›",EditPlatforms);
            Option("数据目录与扩展","路径与自定义    ›",()=>EditPaths(false));
            Option("切换币种",cny?"CNY  ⇄  USD":"USD  ⇄  CNY",()=>{cny=!cny;DisplayReport();});
            Option("更新模型价格",fetchingPrices?"更新中…":(priceCount>0?priceCount+" 个模型":"立即获取"),()=>FetchPrices(true));
            Option("计价与价目表","汇率与单价    ›",Settings);
        }
        var p=target.TranslatePoint(new Point(target.ActualWidth,target.ActualHeight),shell);
        flyout.Margin=new Thickness(0,p.Y+8,Math.Max(12,shell.ActualWidth-p.X),0);
        flyout.Visibility=Visibility.Visible;
        AnimateIn(flyout,-6,130);
        options.Children[dates?scope:0].Focus();
    }
    readonly DrawIcon trayIcon=DrawIcon.ExtractAssociatedIcon(typeof(Meter).Assembly.Location);
    static void ApplyDarkScrollBar(ScrollViewer viewer) {
        viewer.Resources[typeof(ScrollBar)]=System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
 <Setter Property='Width' Value='12'/>
 <Setter Property='Template'><Setter.Value>
  <ControlTemplate TargetType='ScrollBar'>
   <Grid Background='Transparent' Margin='0,2'>
    <Border Background='#151E2C' CornerRadius='2' Width='3'/>
    <Track x:Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
     <Track.Resources>
      <Style TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value>
       <ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate>
      </Setter.Value></Setter></Style>
     </Track.Resources>
     <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
     <Track.Thumb>
      <Thumb MinHeight='24'><Thumb.Template><ControlTemplate TargetType='Thumb'>
       <Grid Background='Transparent'><Border x:Name='bar' Width='5' CornerRadius='4' Background='#465770'/></Grid>
       <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bar' Property='Width' Value='7'/><Setter TargetName='bar' Property='Background' Value='#728CA8'/></Trigger>
        <Trigger Property='IsDragging' Value='True'><Setter TargetName='bar' Property='Background' Value='#59E1C0'/></Trigger>
       </ControlTemplate.Triggers>
      </ControlTemplate></Thumb.Template></Thumb>
     </Track.Thumb>
     <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
    </Track>
   </Grid>
  </ControlTemplate>
 </Setter.Value></Setter>
</Style>");
    }
    ScrollViewer MakeViewer() {
        var viewer=new ScrollViewer {Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(0,0,-15,0)};
        content.Margin=new Thickness(0,0,6,0);
        ApplyDarkScrollBar(viewer);
        return viewer;
    }
}
