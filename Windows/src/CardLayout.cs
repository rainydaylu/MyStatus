using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace MyStatus
{
    // Use one coordinate space for the editor, saved layout and variable-width dashboard.
    internal sealed class CardLayout
    {
        internal const int Width=330,Half=160,Right=Width-Half;
        internal readonly Dictionary<Kind,Rect> Cards=new Dictionary<Kind,Rect>();
        internal readonly int Gap;
        internal CardLayout(int gap){Gap=gap;}
        internal double Bottom {get{return Cards.Values.Select(r=>r.Bottom).DefaultIfEmpty().Max();}}
        internal IEnumerable<Kind> ReadingOrder {get{return Cards.Keys.OrderBy(k=>Cards[k].Y).ThenBy(k=>Cards[k].X);}}

        internal static double HeightFor(Kind k,int size)
        {
            if(size==3)return 168;
            if(size==1)return k>=Kind.Uptime?68:110;
            if(k>=Kind.Uptime)return k==Kind.Uptime?46:74;
            return k==Kind.Power?70:k==Kind.Disk?98:k==Kind.Network?114:132;
        }
        internal static Rect Tile(Kind k,int size,double x,double y)
        {
            return new Rect(size==1?Math.Round(Math.Max(0,Math.Min(Right,x))):0,
                Math.Round(Math.Max(0,y)),size==1?Half:Width,HeightFor(k,size));
        }
        internal Rect At(Kind k,double width)
        {
            var r=Cards[k];
            return new Rect(r.X*width/Width,r.Y,r.Width*width/Width,r.Height);
        }
        // A card at an occupied point keeps its position. Resolve collisions downwards,
        // processing the other cards in visual order, never changing their column.
        internal void Add(Kind k,Rect r)
        {
            foreach(var other in Cards.Values.OrderBy(b=>b.Y)){
                if(r.Right+10<=other.Left||r.Left>=other.Right+10)continue;
                if(r.Bottom+Gap<=other.Top||r.Top>=other.Bottom+Gap)continue;
                r.Y=other.Bottom+Gap;
            }
            Cards.Add(k,r);
        }
        internal CardLayout Place(Kind k,int size,Point pos,bool align)
        {
            var next=new CardLayout(Gap);
            Rect tile=Tile(k,size,pos.X,pos.Y);
            if(align){
                if(tile.X<9)tile.X=0;
                if(tile.X>Right-9)tile.X=Right;
                if(Math.Abs(tile.X-Right/2)<6)tile.X=Right/2;
                var stops=new List<double>{0};
                foreach(var pair in Cards){
                    if(pair.Key==k)continue;
                    var r=pair.Value;
                    stops.Add(r.Top);stops.Add(r.Bottom+Gap);stops.Add(r.Top-Gap-tile.Height);
                }
                var y=stops.Where(t=>t>=0).OrderBy(t=>Math.Abs(t-tile.Top)).First();
                if(Math.Abs(y-tile.Top)<=8)tile.Y=y;
            }
            next.Cards.Add(k,tile);
            foreach(var key in ReadingOrder)if(key!=k)next.Add(key,Cards[key]);
            return next;
        }
    }

    internal sealed partial class Preferences
    {
        internal void Pack()
        {
            props.Remove("freeLayout");
            foreach(Kind k in Order){props.Remove("tileX"+k);props.Remove("tileY"+k);}
        }
        internal void Store(CardLayout layout)
        {
            Set("freeLayout",true);
            foreach(var pair in layout.Cards){
                Set("tileX"+pair.Key,(int)pair.Value.X);Set("tileY"+pair.Key,(int)pair.Value.Y);
            }
            // Preserve the slots of disabled modules.
            var slots=Order.Select((k,i)=>i).Where(i=>layout.Cards.ContainsKey(Order[i])).ToArray();
            int index=0;
            foreach(var k in layout.ReadingOrder)Order[slots[index++]]=k;
        }
        internal CardLayout Board(Kind? resize=null,int size=0)
        {
            var layout=new CardLayout((int)Math.Round(Num("density",100,50,100)*.08));
            var visible=Order.Where(Enabled).ToList();
            if(On("freeLayout")){
                foreach(var k in visible.OrderBy(k=>Num("tileY"+k,9999,0,8192))){
                    var r=CardLayout.Tile(k,Size[(int)k],Num("tileX"+k,0,0,CardLayout.Right),
                        Num("tileY"+k,layout.Cards.Count==0?0:(int)layout.Bottom+layout.Gap,0,8192));
                    layout.Add(k,r);
                }
                if(resize.HasValue&&Enabled(resize.Value))
                    return layout.Place(resize.Value,size,layout.Cards[resize.Value].TopLeft,false);
            }else{
                double y=0;
                Func<Kind,int> value=k=>k==resize?size:Size[(int)k];
                for(int i=0;i<visible.Count;i++){
                    Kind k=visible[i];
                    Rect left=CardLayout.Tile(k,value(k),0,y);layout.Cards.Add(k,left);
                    double bottom=left.Bottom;
                    if(value(k)==1&&i+1<visible.Count&&value(visible[i+1])==1){
                        var other=visible[++i];var right=CardLayout.Tile(other,1,CardLayout.Right,y);
                        layout.Cards.Add(other,right);bottom=Math.Max(bottom,right.Bottom);
                    }
                    y=bottom+layout.Gap;
                }
            }
            return layout;
        }
    }

    internal sealed class DashboardCards:Panel
    {
        internal readonly CardLayout Layout;
        internal DashboardCards(CardLayout layout){Layout=layout;}
        protected override Size MeasureOverride(Size available)
        {
            double width=double.IsInfinity(available.Width)?CardLayout.Width:available.Width;
            foreach(Border box in Children)box.Measure(Layout.At((Kind)box.Tag,width).Size);
            return new Size(width,Layout.Bottom);
        }
        protected override Size ArrangeOverride(Size size)
        {
            foreach(Border box in Children)box.Arrange(Layout.At((Kind)box.Tag,size.Width));
            return size;
        }
    }
}
