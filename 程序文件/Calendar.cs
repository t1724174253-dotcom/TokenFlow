using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

partial class Meter {
    readonly Grid shade = new Grid {Background=ColorOf("#BE060B14"),Visibility=Visibility.Collapsed};
    readonly StackPanel sheet = new StackPanel();
    readonly Grid shell = new Grid();
    readonly string[] units={"单日","月份","年份","日期范围"};
    DateTime selectedStart=Now.Date, selectedEnd=Now.Date;
    DateTime anchor, finish, page;
    int selectedMode, editing;
    bool choosingEnd;
    Button custom;

    static Button Tile(string label,Action act,bool active=false,string fill="Transparent",string color=ink) {
        var b=Btn(label,act);
        b.Margin=new Thickness(0);
        b.Padding=new Thickness(4,3,4,3);
        b.Height=32;
        b.Foreground=ColorOf(active?bg:color);
        b.Background=ColorOf(active?mint:fill);
        b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
        var normal=b.Background;
        b.MouseEnter+=(s,e)=>b.Background=ColorOf(active?"#86F5D7":"#394B61");
        b.MouseLeave+=(s,e)=>b.Background=normal;
        return b;
    }
    void SetupPicker(DockPanel dock) {


        shell.Children.Add(dock);
        shell.Children.Add(shade);
        var panel=Box(sheet,"#192433",20);
        panel.Width=424;
        panel.HorizontalAlignment=HorizontalAlignment.Center;
        panel.VerticalAlignment=VerticalAlignment.Center;
        panel.CornerRadius=new CornerRadius(18);
        panel.BorderBrush=ColorOf("#364760");
        panel.BorderThickness=new Thickness(1);
        shade.Children.Add(panel);
        shade.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==shade)ClosePicker();};
        PreviewKeyDown+=(s,e)=>{
            if(shade.IsVisible && e.Key==Key.Escape){ClosePicker();e.Handled=true;}
        };
        KeyboardNavigation.SetTabNavigation(shade,KeyboardNavigationMode.Cycle);
    }
    void OpenPicker() {
        anchor=selectedStart;
        finish=selectedEnd;
        editing=selectedMode;
        choosingEnd=false;
        page=new DateTime(anchor.Year,anchor.Month,1);
        shade.Visibility=Visibility.Visible;
        shell.Children[0].IsEnabled=false;
        DrawPicker();
    }
    void ClosePicker() {
        shade.Visibility=Visibility.Collapsed;
        shell.Children[0].IsEnabled=true;
        custom.Focus();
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
        Put(heading,0,Text("选择统计时间",18,ink,true));
        var cancel=Tile("×",ClosePicker,false,"Transparent",muted);
        cancel.Width=30;cancel.FontSize=20;cancel.ToolTip="关闭  Esc";
        Put(heading,1,cancel);
        sheet.Children.Add(heading);
        var modes=new UniformGrid {Columns=4};
        for(int i=0;i<4;i++) {
            int index=i;
            var b=Tile(units[i],()=>SetMode(index),i==editing);
            b.Margin=new Thickness(1);
            modes.Children.Add(b);
        }
        var strip=Box(modes,"#0E1724",3);
        strip.Margin=new Thickness(0,10,0,12);
        sheet.Children.Add(strip);
        int baseYear=2000+((page.Year-2000)/12)*12;
        bool calendar=editing==0 || editing==3;
        string title=calendar?page.ToString("yyyy 年 M 月"):
            editing==1?page.ToString("yyyy 年"):baseYear+" – "+(baseYear+11);
        var nav=Columns(1,0,0,0);
        Put(nav,0,Text(title,16,ink,true));
        var reset=Tile(calendar?"今天":"当年",()=>{
            if(calendar) PickDate(today);
            else {page=new DateTime(today.Year,today.Month,1);DrawPicker();}
        },false,"Transparent",mint);
        reset.Width=54;Put(nav,1,reset);
        for(int k=0;k<2;k++) {
            int step=k==0?-1:1;
            var arrow=Tile(k==0?"‹":"›",()=>MovePage(step),false,"#27374B");
            arrow.FontSize=21;arrow.Width=33;arrow.Margin=new Thickness(5,0,0,0);
            arrow.Padding=new Thickness(0,0,0,3);
            int current=calendar?page.Year*12+page.Month:editing==1?page.Year:baseYear;
            int floor=calendar?24001:2000;
            int ceiling=calendar?today.Year*12+today.Month:editing==1?today.Year:today.Year-11;
            arrow.IsEnabled=k==0?current>floor:current<ceiling;
            if(!arrow.IsEnabled) arrow.Opacity=.32;
            Put(nav,k+2,arrow);
        }
        sheet.Children.Add(nav);
        var grid=new UniformGrid {Columns=calendar?7:4, Margin=new Thickness(0,8,0,12)};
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
                string fg=date==today?mint:date.Month==page.Month?ink:"#8291A9";
                var b=Tile(date.Day.ToString(),()=>PickDate(date),endpoint,
                    inside?"#21504F":date==today?"#213F46":"Transparent",fg);
                b.Height=30;b.Margin=new Thickness(1,1,1,1);b.FontSize=14;
                if(!enabled){b.IsEnabled=false;b.Opacity=.27;}
                if(date==today)b.FontWeight=FontWeights.Bold;
                b.ToolTip=date.ToString("yyyy 年 M 月 d 日");
                grid.Children.Add(b);
            }
        } else {
            for(int i=0;i<12;i++) {
                var date=editing==1?new DateTime(page.Year,i+1,1):new DateTime(baseYear+i,1,1);
                bool selected=anchor.Year==date.Year && (editing==2 || anchor.Month==date.Month);
                var b=Tile(editing==1?(i+1)+" 月":date.Year.ToString(),()=>PickDate(date),selected,"#223044");
                b.Margin=new Thickness(4);b.Height=50;b.FontSize=15;
                if(date>today){b.IsEnabled=false;b.Opacity=.3;}
                grid.Children.Add(b);
            }
        }
        sheet.Children.Add(grid);
        sheet.Children.Add(new Border{Height=1,Background=ColorOf("#304055")});
        var foot=Columns(1,0);
        foot.Margin=new Thickness(0,12,0,0);
        string labelText=anchor.ToString("yyyy/MM/dd");
        if(editing==1)labelText=anchor.ToString("yyyy 年 M 月");
        if(editing==2)labelText=anchor.ToString("yyyy 年");
        if(editing==3)labelText+=choosingEnd?"    →    请选择结束日":"    →    "+finish.ToString("yyyy/MM/dd");
        Put(foot,0,Text(labelText,13,choosingEnd?mint:ink,true));
        var apply=Tile("应用",Commit,true);
        apply.Width=80;apply.Height=34;apply.IsEnabled=!choosingEnd;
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
