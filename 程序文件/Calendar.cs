using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

partial class Meter {
    readonly Grid shade=new Grid {Background=ColorOf("#A804070D"),Visibility=Visibility.Collapsed};
    readonly StackPanel sheet=new StackPanel();
    readonly Grid shell=new Grid();
    Border modalPanel;
    readonly string[] units={"单日","月份","年份","日期范围"};
    DateTime selectedStart=Now.Date, selectedEnd=Now.Date;
    DateTime anchor, finish, page;
    int selectedMode, editing;
    bool choosingEnd;
    Button custom;

    static Button Tile(string label,Action act,bool active=false,string fill="Transparent",string color=soft,int radius=8) {
        var b=Btn(label,act,radius);
        b.Margin=new Thickness(0);
        b.Padding=new Thickness(4,3,4,3);
        b.Height=32;
        b.Foreground=ColorOf(active?bg:color);
        b.Background=ColorOf(active?mint:fill);
        b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
        var normal=b.Background;
        b.MouseEnter+=(s,e)=>b.Background=ColorOf(active?"#7BF0D1":"#2D3E54");
        b.MouseLeave+=(s,e)=>b.Background=normal;
        return b;
    }
    void SetupPicker(DockPanel dock) {
        shell.Children.Add(dock);
        shell.Children.Add(shade);
        modalPanel=new Border {
            Width=428,
            Padding=new Thickness(22),
            HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,
            Background=Grad("#1B2536","#131B28"),
            BorderBrush=Grad("#455A78","#223045"),
            BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(18),
            Child=sheet,
            Effect=new DropShadowEffect{BlurRadius=36,ShadowDepth=12,Opacity=.55,Color=Colors.Black}
        };
        shade.Children.Add(modalPanel);
        shade.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==shade)ClosePicker();};
        PreviewKeyDown+=(s,e)=>{
            if(shade.IsVisible && e.Key==Key.Escape){ClosePicker();e.Handled=true;}
        };
        KeyboardNavigation.SetTabNavigation(shade,KeyboardNavigationMode.Cycle);
    }
    void OpenModal(double width=428) {
        modalPanel.Width=width;
        shade.Visibility=Visibility.Visible;
        shell.Children[0].IsEnabled=false;
        AnimateIn(modalPanel,8,150);
    }
    void OpenPicker() {
        anchor=selectedStart;
        finish=selectedEnd;
        editing=selectedMode;
        choosingEnd=false;
        page=new DateTime(anchor.Year,anchor.Month,1);
        OpenModal(428);
        DrawPicker();
    }
    void ClosePicker() {
        shade.Visibility=Visibility.Collapsed;
        shell.Children[0].IsEnabled=true;
        rateInfo=null;
        modalPanel.Width=428;
        if(custom!=null)custom.Focus();
    }
    void Commit() {
        if(choosingEnd)return;
        selectedMode=editing;
        selectedStart=anchor;
        selectedEnd=finish;
        scope=4;
        ClosePicker();
        DisplayReport();
    }
    void PickDate(DateTime date) {
        if(editing==3 && choosingEnd) {
            finish=date<anchor?anchor:date;
            if(date<anchor)anchor=date;
            choosingEnd=false;
        } else {
            anchor=finish=date;
            choosingEnd=editing==3;
        }
        page=new DateTime(date.Year,date.Month,1);
        DrawPicker();
    }
    void SetMode(int index) {
        if(editing==index)return;
        editing=index;
        choosingEnd=false;
        finish=anchor;
        page=new DateTime(anchor.Year,anchor.Month,1);
        DrawPicker();
    }
    void MovePage(int delta) {
        page=page.AddMonths(delta*(editing==2?144:editing==1?12:1));
        DrawPicker();
    }
    void DrawPicker() {
        sheet.Children.Clear();
        var today=Now.Date;
        var heading=Columns(1,0);
        Put(heading,0,Text("选择统计时间",18,soft,true));
        var cancel=Tile("×",ClosePicker,false,"Transparent",muted,8);
        cancel.Width=30;cancel.Height=30;cancel.FontSize=18;cancel.ToolTip="关闭  Esc";
        Put(heading,1,cancel);
        sheet.Children.Add(heading);
        var modes=new UniformGrid {Columns=4};
        for(int i=0;i<4;i++) {
            int index=i;
            var b=Tile(units[i],()=>SetMode(index),i==editing,"Transparent",i==editing?bg:muted,7);
            b.Margin=new Thickness(2);b.Height=29;
            modes.Children.Add(b);
        }
        var strip=new Border {
            Background=ColorOf("#0D141F"),
            BorderBrush=ColorOf("#243247"),
            BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(10),
            Padding=new Thickness(3),
            Margin=new Thickness(0,12,0,14),
            Child=modes
        };
        sheet.Children.Add(strip);
        int baseYear=2000+((page.Year-2000)/12)*12;
        bool calendar=editing==0 || editing==3;
        string title=calendar?page.ToString("yyyy 年 M 月"):
            editing==1?page.ToString("yyyy 年"):baseYear+" – "+(baseYear+11);
        var nav=Columns(1,0,0,0);
        Put(nav,0,Text(title,16,soft,true));
        var reset=Tile(calendar?"今天":"当年",()=>{
            if(calendar) PickDate(today);
            else {page=new DateTime(today.Year,today.Month,1);DrawPicker();}
        },false,"Transparent",mint,7);
        reset.Width=54;reset.Height=30;Put(nav,1,reset);
        for(int k=0;k<2;k++) {
            int step=k==0?-1:1;
            var arrow=Tile(k==0?"‹":"›",()=>MovePage(step),false,"#223044",soft,8);
            arrow.FontSize=20;arrow.Width=34;arrow.Height=30;arrow.Margin=new Thickness(5,0,0,0);
            arrow.Padding=new Thickness(0,0,0,3);
            arrow.BorderBrush=ColorOf("#33455F");arrow.BorderThickness=new Thickness(1);
            int current=calendar?page.Year*12+page.Month:editing==1?page.Year:baseYear;
            int floor=calendar?24001:2000;
            int ceiling=calendar?today.Year*12+today.Month:editing==1?today.Year:today.Year-11;
            arrow.IsEnabled=k==0?current>floor:current<ceiling;
            if(!arrow.IsEnabled) arrow.Opacity=.32;
            Put(nav,k+2,arrow);
        }
        sheet.Children.Add(nav);
        var grid=new UniformGrid {Columns=calendar?7:4, Margin=new Thickness(0,10,0,14)};
        if(calendar) {
            foreach(char day in "一二三四五六日") {
                var label=Text(day.ToString(),12,muted);
                label.HorizontalAlignment=HorizontalAlignment.Center;
                label.Height=26;
                grid.Children.Add(label);
            }
            DateTime start=page.AddDays(-(((int)page.DayOfWeek+6)%7));
            for(int i=0;i<42;i++) {
                DateTime date=start.AddDays(i);
                bool endpoint=date==anchor || date==finish;
                bool inside=date>anchor && date<finish;
                bool enabled=date<=today && date.Year>=2000;
                string fg=date==today?mint:date.Month==page.Month?soft:"#6E7F99";
                var b=Tile(date.Day.ToString(),()=>PickDate(date),endpoint,
                    inside?"#1B4347":date==today?"#18353B":"Transparent",fg,8);
                b.Height=32;b.Margin=new Thickness(1.5);b.FontSize=13;
                if(date==today && !endpoint) {
                    b.BorderBrush=ColorOf("#459E8E");
                    b.BorderThickness=new Thickness(1);
                }
                if(!enabled){b.IsEnabled=false;b.Opacity=.25;}
                if(date==today)b.FontWeight=FontWeights.Bold;
                b.ToolTip=date.ToString("yyyy 年 M 月 d 日");
                grid.Children.Add(b);
            }
        } else {
            for(int i=0;i<12;i++) {
                var date=editing==1?new DateTime(page.Year,i+1,1):new DateTime(baseYear+i,1,1);
                bool selected=anchor.Year==date.Year && (editing==2 || anchor.Month==date.Month);
                var b=Tile(editing==1?(i+1)+" 月":date.Year.ToString(),()=>PickDate(date),selected,"#1F2D40",soft,10);
                b.Margin=new Thickness(4);b.Height=48;b.FontSize=14;
                if(!selected) {
                    b.BorderBrush=ColorOf("#2E4059");
                    b.BorderThickness=new Thickness(1);
                }
                if(date>today){b.IsEnabled=false;b.Opacity=.28;}
                grid.Children.Add(b);
            }
        }
        sheet.Children.Add(grid);
        sheet.Children.Add(new Border{Height=1,Background=ColorOf("#29374B")});
        var foot=Columns(1,0);
        foot.Margin=new Thickness(0,14,0,0);
        string labelText=anchor.ToString("yyyy/MM/dd");
        if(editing==1)labelText=anchor.ToString("yyyy 年 M 月");
        if(editing==2)labelText=anchor.ToString("yyyy 年");
        if(editing==3)labelText+=choosingEnd?"    →    请选择结束日":"    →    "+finish.ToString("yyyy/MM/dd");
        Put(foot,0,Text(labelText,13,choosingEnd?mint:soft,true));
        var apply=Tile("应用",Commit,true,"Transparent",bg,8);
        apply.Width=84;apply.Height=34;apply.IsEnabled=!choosingEnd;
        if(choosingEnd)apply.Opacity=.35;
        Put(foot,1,apply);
        sheet.Children.Add(foot);
        cancel.Focus();
    }
    void Period(DateTime today,DateTime earliest,out DateTime from,out DateTime through) {
        from=through=today;
        switch(scope) {
            case 0:return;
            case 1:from=today.AddDays(-(((int)today.DayOfWeek+6)%7));return;
            case 2:from=new DateTime(today.Year,today.Month,1);return;
            case 3:from=earliest>today?today:earliest;return;
        }
        from=selectedStart;through=selectedEnd;
        if(selectedMode==1 || selectedMode==2) {
            from=new DateTime(from.Year,selectedMode==1?from.Month:1,1);
            through=(selectedMode==1?from.AddMonths(1):from.AddYears(1)).AddDays(-1);
            if(through>today)through=today;
        }
    }
}
