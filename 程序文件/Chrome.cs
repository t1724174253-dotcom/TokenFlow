using System;
using DrawIcon=System.Drawing.Icon;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;

partial class Meter {
    Button WindowButton(string glyph,string hint,Action click) {
        var b=Tile(glyph,click,false,"Transparent","#B6C3D8");
        b.Width=36;b.Height=32;b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.FontSize=11;
        b.ToolTip=hint;
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        WindowChrome.SetIsHitTestVisibleInChrome(b,true);
        return b;
    }
    void SetupHeader(Grid head) {
        WindowChrome.SetWindowChrome(this,new WindowChrome {
            CaptionHeight=52, ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),
            CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false
        });
        var brand=new StackPanel {Orientation=Orientation.Horizontal,Height=34};
        var logo=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(trayIcon.Handle,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        brand.Children.Add(new Image{Source=logo,Height=26,Width=26,Margin=new Thickness(0,0,9,0)});
        brand.Children.Add(Text("TokenFlow",20,ink,true));
        Put(head,0,brand);
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(14,0,0,0)};
        buttons.Children.Add(WindowButton("\uE921","最小化",()=>SystemCommands.MinimizeWindow(this)));
        var expand=WindowButton("\uE922","最大化",()=>{
            if(WindowState==WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        });
        StateChanged+=(s,e)=>{
            bool full=WindowState==WindowState.Maximized;
            shell.Margin=full?SystemParameters.WindowResizeBorderThickness:new Thickness(0);
            expand.Content=full?"\uE923":"\uE922";
            expand.ToolTip=full?"还原":"最大化";
            System.Windows.Automation.AutomationProperties.SetName(expand,(string)expand.ToolTip);
        };
        buttons.Children.Add(expand);
        var close=WindowButton("\uE8BB","隐藏到托盘",Close);
        close.MouseEnter+=(s,e)=>{close.Background=ColorOf("#CC4157");close.Foreground=ColorOf("#FFFFFF");};
        close.MouseLeave+=(s,e)=>close.Foreground=ColorOf("#B6C3D8");
        buttons.Children.Add(close);
        Put(head,4,buttons);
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
    Button MenuButton(string glyph,TextBlock label,Action open,string hint) {
        var b=Tile("",open,false,"#222F42");
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(Symbol(glyph,14,mint));
        label.Margin=new Thickness(9,0,12,0);
        row.Children.Add(label);
        row.Children.Add(Symbol("\uE70D",10,muted));
        b.Content=row;b.Height=34;b.Padding=new Thickness(13,0,13,0);
        b.Margin=new Thickness(8,0,0,0);
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        return b;
    }
    void SetupMenus(Grid head) {
        periodLabel=Text("",13,ink,true);
        UpdatePeriod();
        custom=MenuButton("\uE787",periodLabel,()=>ToggleMenu(custom),"选择日期");
        settingsButton=MenuButton("\uE713",Text("设置",13,ink,true),()=>ToggleMenu(settingsButton),"设置");
        var refresh=WindowButton("\uE72C","刷新用量和汇率",()=>{FetchRate(true);RefreshData();});
        refresh.FontSize=15;refresh.Margin=new Thickness(6,0,0,0);
        Put(head,1,custom);Put(head,2,settingsButton);Put(head,3,refresh);
        flyout=Box(options,"#1D293A",6);
        flyout.BorderBrush=ColorOf("#37485F");flyout.BorderThickness=new Thickness(1);
        flyout.HorizontalAlignment=HorizontalAlignment.Right;
        flyout.VerticalAlignment=VerticalAlignment.Top;
        flyout.Visibility=Visibility.Collapsed;
        flyout.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=20,ShadowDepth=5,Opacity=.32};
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
        previous.Focus();
    }
    void Option(string label,string hint,Action action,bool active=false) {
        var b=Tile("",()=>{DismissMenu();action();},false,active?"#203F44":"Transparent");
        var row=Columns(1,0);
        row.Width=flyout.Width-40;
        Put(row,0,Text(label,13,active?mint:ink,active));
        Put(row,1,active?Symbol("\uE73E",13,mint):Text(hint,12,muted));
        b.Height=38;b.Content=row;
        System.Windows.Automation.AutomationProperties.SetName(b,label+" "+hint);
        options.Children.Add(b);
    }
    void ToggleMenu(Button target) {
        if(owner==target){DismissMenu();return;}
        DismissMenu();owner=target;
        options.Children.Clear();
        bool dates=target==custom;
        flyout.Width=dates?186:220;
        if(dates) {
            for(int i=0;i<presets.Length;i++){
                int index=i;
                Option(presets[i],"",()=>{scope=index;DisplayReport();},scope==i);
            }
            Option("自选日期","›",OpenPicker,scope==4);
        } else {
            Option("显示平台",visible.Count+" / "+keys.Length+"    ›",EditPlatforms);
            Option("切换币种",cny?"CNY  ⇄  USD":"USD  ⇄  CNY",()=>{cny=!cny;DisplayReport();});
            Option("计价设置","汇率与单价    ›",Settings);
        }
        var p=target.TranslatePoint(new Point(target.ActualWidth,target.ActualHeight),shell);
        flyout.Margin=new Thickness(0,p.Y+8,Math.Max(12,shell.ActualWidth-p.X),0);
        flyout.Visibility=Visibility.Visible;
        options.Children[dates?scope:0].Focus();
    }
    readonly DrawIcon trayIcon=DrawIcon.ExtractAssociatedIcon(typeof(Meter).Assembly.Location);
    ScrollViewer MakeViewer() {
        var viewer=new ScrollViewer {Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(0,0,-15,0)};
        content.Margin=new Thickness(0,0,4,0);
        viewer.Resources[typeof(ScrollBar)]=System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
 <Setter Property='Width' Value='12'/>
 <Setter Property='Template'><Setter.Value>
  <ControlTemplate TargetType='ScrollBar'>
   <Grid Background='Transparent' Margin='0,2'>
    <Border Background='#192332' CornerRadius='2' Width='3'/>
    <Track x:Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
     <Track.Resources>
      <Style TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value>
       <ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate>
      </Setter.Value></Setter></Style>
     </Track.Resources>
     <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
     <Track.Thumb>
      <Thumb MinHeight='24'><Thumb.Template><ControlTemplate TargetType='Thumb'>
       <Grid Background='Transparent'><Border x:Name='bar' Width='5' CornerRadius='4' Background='#52647E'/></Grid>
       <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bar' Property='Width' Value='7'/><Setter TargetName='bar' Property='Background' Value='#7B96B4'/></Trigger>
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
        return viewer;
    }
}

