using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MyStatus
{
    internal sealed partial class Dashboard
    {
        StackPanel list;TextBox filter;TextBlock clipInfo;
        string category="全部";
        Clip[] matches=new Clip[0];int selected;
        ClipPreview clipWindow;
        void ClosePreview(){if(clipWindow!=null){clipWindow.Close();clipWindow=null;}}
        void ShowClip(Clip c,Border row)
        {
            if(Page!=2||!IsVisible)return;
            selected=Array.IndexOf(matches,c);ClosePreview();
            clipWindow=new ClipPreview(this,P,c);
            double y=row.TranslatePoint(new Point(),this).Y+Top;
            clipWindow.Left=Math.Max(host.Work.Left+8,Left-clipWindow.Width-9);
            clipWindow.MaxHeight=host.Work.Height-30;clipWindow.Top=Top;
            clipWindow.Show();clipWindow.Top=Math.Max(host.Work.Top+10,Math.Min(host.Work.Bottom-clipWindow.ActualHeight-10,y));
        }
        internal void ClipboardChanged()
        {
            if(Page==2)Dispatcher.BeginInvoke(new Action(delegate{if(Page==2)PopulateClips();}));
        }
        void ClipboardView(StackPanel panel)
        {
            var c=host.Clipboard;
            clipInfo=Small(!c.Enabled?"开启后记录新复制的文字、图片、表格、富文本和文件。私密标记会被跳过。":
                c.StorageError?"历史文件读写失败，当前记录仅在内存中。":"双击复制   ·   右键管理   ·   ↑↓ 选择");
            var line=Pair(clipInfo,Glyph("\uE713","剪贴板设置",delegate{host.OpenSettings(-4);}));line.Margin=new Thickness(0,0,0,8);panel.Children.Add(line);
            if(!c.Enabled){
                panel.Children.Add(ActionButton("开启剪贴板历史",null,delegate{
                    if(c.SetEnabled(true)){prefs.Set("history",true);host.Apply();}
                    else clipInfo.Text="系统未允许启动监听。";
                },true,true,38));return;
            }
            filter=new TextBox{Background=Brushes.Transparent,BorderThickness=new Thickness(0),Foreground=P.Ink,
                CaretBrush=P.Blue,VerticalContentAlignment=VerticalAlignment.Center,MinHeight=24,FontSize=14,ToolTip="搜索"};
            var search=new DockPanel();var glyph=RowGlyph("\uE721");DockPanel.SetDock(glyph,Dock.Left);search.Children.Add(glyph);search.Children.Add(filter);
            panel.Children.Add(Surface(search,15,7));
            var names=new[]{"全部","置顶","片段","图片","表格"};
            var tabs=Choice(names,Array.IndexOf(names,category),delegate(int i){category=names[i];Refresh();});
            tabs.Margin=new Thickness(0,9,0,6);panel.Children.Add(tabs);list=new StackPanel();
            filter.TextChanged+=delegate{selected=0;PopulateClips();};
            filter.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(matches.Length==0)return;
                if(e.Key==Key.Enter){CopyClip(matches[selected],false);e.Handled=true;}
                if(e.Key==Key.Down||e.Key==Key.Up){
                    selected=Math.Min(matches.Length-1,Math.Max(0,selected+(e.Key==Key.Down?1:-1)));
                    var row=(Border)list.Children[selected];row.BringIntoView();ShowClip(matches[selected],row);e.Handled=true;
                }
            };
            panel.Children.Add(list);PopulateClips();Dispatcher.BeginInvoke(new Action(delegate{if(filter!=null)filter.Focus();}));
        }
        void CopyClip(Clip c,bool plain)
        {
            if(host.Clipboard.Copy(c,plain))Dismiss();else if(clipInfo!=null)clipInfo.Text="复制失败，请再试一次。";
        }
        void PopulateClips()
        {
            ClosePreview();if(list==null||!host.Clipboard.Enabled)return;
            list.Children.Clear();var c=host.Clipboard;
            matches=c.Items.Where(t=>(category=="全部"||category==t.Type||(category=="置顶"&&t.Pinned)||category==t.Tag)
                &&(t.Caption.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0||t.App.IndexOf(filter.Text,StringComparison.OrdinalIgnoreCase)>=0))
                .OrderByDescending(t=>t.Pinned).ToArray();selected=0;
            foreach(var clip in matches){
                var entry=clip;string value=entry.Caption;
                var text=Label((entry.Pinned?"★  ":"")+value.Substring(0,Math.Min(value.Length,230)).Replace("\r"," ").Replace("\n"," "),P.Ink,13,true);
                text.TextWrapping=TextWrapping.Wrap;text.MaxHeight=42;text.LineHeight=20;
                var words=new StackPanel();words.Children.Add(text);
                var metadata=Pair(Label(entry.Type+"   "+entry.App,P.Sub,11),Label(entry.At.ToString("MM-dd HH:mm"),P.Sub,11));
                metadata.Margin=new Thickness(0,7,0,0);words.Children.Add(metadata);
                var view=new DockPanel();
                if(entry.Image||entry.Type=="颜色"){
                    var icon=new Border{Width=37,Height=37,Margin=new Thickness(0,0,10,0),CornerRadius=new CornerRadius(6)};
                    if(entry.Image)icon.Child=new Image{Source=entry.Preview(82),Stretch=Stretch.Uniform};
                    else icon.Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+value.TrimStart('#')));
                    DockPanel.SetDock(icon,Dock.Left);view.Children.Add(icon);
                }
                view.Children.Add(words);
                var item=Surface(view,12,10);item.Margin=new Thickness(0,6,0,0);item.Focusable=true;item.Cursor=Cursors.Hand;
                item.MouseEnter+=delegate{item.Background=P.Over;ShowClip(entry,item);};
                item.MouseLeave+=delegate{item.Background=P.Card;};
                item.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){item.Focus();if(e.ClickCount==2)CopyClip(entry,false);else ShowClip(entry,item);};
                item.KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Enter)CopyClip(entry,false);};
                var menu=new ContextMenu();
                Action<string,Action> add=delegate(string name,Action run){var mi=new MenuItem{Header=name};mi.Click+=delegate{run();};menu.Items.Add(mi);};
                add("复制",delegate{CopyClip(entry,false);});
                if(entry.Text.Length>0)add("仅复制文本",delegate{CopyClip(entry,true);});
                add(entry.Pinned?"取消置顶":"置顶",delegate{entry.Pinned=!entry.Pinned;c.Notify();});
                add(entry.Tag==""?"添加到片段":"移出片段",delegate{entry.Tag=entry.Tag==""?"片段":"";c.Notify();});
                add("删除记录",delegate{c.Delete(entry);});
                item.ContextMenu=menu;list.Children.Add(item);
            }
            if(matches.Length==0){var empty=Small("没有匹配的剪贴板记录");empty.Margin=new Thickness(0,18,0,14);list.Children.Add(empty);}
        }
    }
    internal sealed class ClipPreview:Glass
    {
        internal ClipPreview(Dashboard owner,Palette p,Clip entry):base(p,20,378)
        {
            Title="MyStatus · 预览";ShowActivated=false;Owner=owner;
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;owner.Dismiss();}};
            var panel=new StackPanel{Margin=new Thickness(15)};
            var title=Label(entry.Type,P.Ink,15,true);title.Margin=new Thickness(0,0,0,9);panel.Children.Add(title);
            if(entry.Image)panel.Children.Add(new Image{Source=entry.Preview(960),MaxHeight=310,Stretch=Stretch.Uniform});
            if(entry.Type=="颜色")panel.Children.Add(new Border{Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+entry.Text.TrimStart('#'))),
                Width=90,Height=90,CornerRadius=new CornerRadius(45),Margin=new Thickness(10)});
            if(entry.Type=="表格"&&entry.Text.Contains("\t")){
                var table=new Grid();int j=0;
                foreach(var row in entry.Text.Substring(0,Math.Min(65536,entry.Text.Length)).Split(new[]{'\n'},101).Take(100)){
                    table.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});int i=0;
                    foreach(var val in row.Split('\t').Take(24)){
                        if(table.ColumnDefinitions.Count<=i)table.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                        var cell=Surface(Label(val.TrimEnd('\r'),p.Ink,12),0,5);cell.MaxWidth=220;cell.BorderBrush=p.Track;
                        Grid.SetRow(cell,j);Grid.SetColumn(cell,i++);table.Children.Add(cell);
                    }j++;
                }
                panel.Children.Add(new ScrollViewer{Content=table,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=300});
            }else if(entry.Text.Length>0){
                var txt=Small(entry.Text.Substring(0,Math.Min(entry.Text.Length,12000)));txt.Foreground=p.Ink;txt.FontSize=13;
                panel.Children.Add(new ScrollViewer{Content=txt,MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            }
            var info=Small(entry.App+"    ·    "+entry.At.ToString("yyyy-MM-dd HH:mm:ss"));info.Margin=new Thickness(0,14,0,0);panel.Children.Add(info);Content=panel;
        }
    }
}
