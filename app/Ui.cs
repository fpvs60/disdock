using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DockApp {
 // Briques d'interface WPF au style de Dock (cartes, boutons, badges, tableaux, champs).
 static class Ui {
  public static ResourceDictionary Theme;
  public static Action<string> OnError=delegate{};
  public static Action<string> OnNotice=delegate{};
  public static readonly CultureInfo Fr=new CultureInfo("fr-FR");
  public static readonly FontFamily Serif=new FontFamily("Georgia"),Sans=new FontFamily("Segoe UI"),Mono=new FontFamily("Consolas");

  public static void LoadTheme(){
   using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("DockUI.Theme.xaml"))Theme=(ResourceDictionary)XamlReader.Load(s);
  }
  public static Brush B(string key){return (Brush)Theme[key];}
  public static Style S(string key){return (Style)Theme[key];}
  public static Brush Hex(string hex){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;}

  // ---------- Texte ----------
  public static TextBlock T(string text,double size=13,string brush="Text",bool bold=false,bool wrap=true){
   return new TextBlock{Text=text??"",FontSize=size,Foreground=B(brush),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap,TextTrimming=wrap?TextTrimming.None:TextTrimming.CharacterEllipsis};
  }
  public static TextBlock Small(string text){return T(text,11.5,"Secondary");}
  public static TextBlock H2(string text){return T(text,15,"Text",true,false);}
  public static TextBlock Eyebrow(string text){var t=T(text.ToUpper(Fr),9.5,"Secondary",true,false);t.Margin=new Thickness(12,0,0,8);return t;}

  // ---------- Conteneurs ----------
  public static Border Card(UIElement child,double pad=18){
   return new Border{Background=B("Panel"),BorderBrush=B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Padding=new Thickness(pad),Child=child,SnapsToDevicePixels=true};
  }
  // Carte avec en-tête (titre + éléments à droite) puis contenu
  public static Border Panel(string title,UIElement right,UIElement body){
   var grid=new Grid();grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});grid.RowDefinitions.Add(new RowDefinition());
   var head=new DockPanel{Margin=new Thickness(18,14,18,10),LastChildFill=false};
   var h=H2(title);DockPanel.SetDock(h,Dock.Left);head.Children.Add(h);
   if(right!=null){DockPanel.SetDock(right,Dock.Right);head.Children.Add(right);}
   grid.Children.Add(head);
   var content=new Border{Padding=new Thickness(18,2,18,16),Child=body};Grid.SetRow(content,1);grid.Children.Add(content);
   return Card(grid,0);
  }
  public static WrapPanel Row(params UIElement[] items){
   var w=new WrapPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   foreach(var i in items)if(i!=null){var fe=i as FrameworkElement;if(fe!=null)fe.Margin=new Thickness(0,0,8,6);w.Children.Add(i);}
   return w;
  }
  public static StackPanel Stack(double gap,params UIElement[] items){
   var s=new StackPanel();
   // gap > 0 : espace vertical imposé ; gap = 0 : on garde les marges propres à chaque élément.
   foreach(var i in items)if(i!=null){var fe=i as FrameworkElement;if(fe!=null&&gap>0&&s.Children.Count>0)fe.Margin=new Thickness(fe.Margin.Left,gap,fe.Margin.Right,fe.Margin.Bottom);s.Children.Add(i);}
   return s;
  }
  public static Grid Columns(double gap,params UIElement[] items){
   var g=new Grid();
   for(int i=0;i<items.Length;i++){g.ColumnDefinitions.Add(new ColumnDefinition());var fe=items[i] as FrameworkElement;if(fe!=null&&i>0)fe.Margin=new Thickness(gap,0,0,0);Grid.SetColumn(items[i],i);g.Children.Add(items[i]);}
   return g;
  }
  public static Rectangle Separator(){return new Rectangle{Height=1,Fill=B("Line"),Margin=new Thickness(0,6,0,6)};}

  // ---------- Boutons ----------
  public static Button Btn(string label,Func<Task> action,string style="DkButton"){
   var b=new Button{Content=label,Style=S(style)};
   b.Click+=async(o,e)=>{await Run(action);};
   return b;
  }
  public static async Task Run(Func<Task> action){
   try{await action();}
   catch(OperationCanceledException){}
   catch(Exception ex){OnError(ex.Message);}
  }

  // ---------- Champs ----------
  public static TextBox Input(string text=""){return new TextBox{Text=text??"",Style=S("DkInput")};}
  public static FrameworkElement Field(string label,UIElement control){
   var s=new StackPanel();var l=Small(label);l.Margin=new Thickness(0,0,0,5);s.Children.Add(l);s.Children.Add(control);return s;
  }
  public static TextBox ReadOnlyBox(string text,bool mono=true,double maxHeight=240){
   return new TextBox{Text=text??"",IsReadOnly=true,TextWrapping=TextWrapping.Wrap,FontFamily=mono?Mono:Sans,FontSize=mono?11.5:12.5,Background=B("Bg"),BorderBrush=B("Line"),BorderThickness=new Thickness(1),Padding=new Thickness(8,6,8,6),MaxHeight=maxHeight,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Foreground=B("Text")};
  }

  // ---------- Formatage ----------
  public static string Num(double v,int dec=2){string s=v.ToString("N"+dec,Fr);if(dec>0&&s.Contains(","))s=s.TrimEnd('0').TrimEnd(',');return s;}
  public static string NumOr(object raw,int dec=2,string suffix=""){if(raw==null)return "—";double d;if(!double.TryParse(Convert.ToString(raw,CultureInfo.InvariantCulture),NumberStyles.Any,CultureInfo.InvariantCulture,out d))return "—";return Num(d,dec)+suffix;}
  public static string Usd(double v){if(Math.Abs(v)<0.005)v=0;return v.ToString("N2",Fr)+" $";}
  public static string When(double unix){if(unix<=0)return "—";return DateTimeOffset.FromUnixTimeMilliseconds((long)(unix*1000)).ToLocalTime().ToString("dd/MM/yy HH:mm",Fr);}
  public static string Pct(double ratio){return Math.Round(ratio*100).ToString(Fr)+" %";}
 }

 // Pastille d'état : ok (vert doux), off (gris), warn (ambre), bad (rouge).
 sealed class Badge : Border {
  readonly TextBlock text=new TextBlock{FontSize=10.5,FontWeight=FontWeights.Medium,VerticalAlignment=VerticalAlignment.Center};
  readonly Ellipse dot=new Ellipse{Width=6,Height=6,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};
  public Badge(string label,string kind=""){CornerRadius=new CornerRadius(6);Padding=new Thickness(7,3,8,3);VerticalAlignment=VerticalAlignment.Center;HorizontalAlignment=HorizontalAlignment.Left;var s=new StackPanel{Orientation=Orientation.Horizontal};s.Children.Add(dot);s.Children.Add(text);Child=s;Set(label,kind);}
  public void Set(string label,string kind=""){
   text.Text=label;string bg="#EAF3EC",fg="#21684F";
   if(kind=="off"){bg="#F0F1EF";fg="#737D76";}else if(kind=="warn"){bg="#FFF3DC";fg="#8A5A12";}else if(kind=="bad"){bg="#FBE9E7";fg="#A64940";}
   Background=Ui.Hex(bg);var f=Ui.Hex(fg);text.Foreground=f;dot.Fill=f;
  }
 }

 // Paires libellé / valeur (équivalent d'un <dl>).
 sealed class KeyValues : Grid {
  public KeyValues(){ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});ColumnDefinitions.Add(new ColumnDefinition());Margin=new Thickness(0,0,0,12);}
  public void Set(params string[][] rows){
   Children.Clear();RowDefinitions.Clear();
   for(int i=0;i<rows.Length;i++){
    RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
    var k=Ui.T(rows[i][0],12,"Secondary",false,false);k.Margin=new Thickness(0,0,16,6);Grid.SetRow(k,i);Children.Add(k);
    var v=Ui.T(rows[i][1],12);v.Margin=new Thickness(0,0,0,6);Grid.SetRow(v,i);Grid.SetColumn(v,1);Children.Add(v);
   }
  }
 }

 // Tableau simple : en-têtes + lignes d'éléments, séparateurs fins.
 sealed class Table : Grid {
  readonly string[] headers;
  public Table(string[] headers,double[] stars){
   this.headers=headers;
   for(int i=0;i<headers.Length;i++)ColumnDefinitions.Add(new ColumnDefinition{Width=stars!=null&&i<stars.Length&&stars[i]<0?GridLength.Auto:new GridLength(stars!=null&&i<stars.Length?stars[i]:1,GridUnitType.Star)});
   Clear();
  }
  public void Clear(){
   Children.Clear();RowDefinitions.Clear();
   RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
   for(int i=0;i<headers.Length;i++){var h=Ui.T(headers[i],10.5,"Secondary",false,false);h.Margin=new Thickness(6,4,6,8);Grid.SetColumn(h,i);Children.Add(h);}
   AddLine();
  }
  void AddLine(){RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});var r=new Rectangle{Height=1,Fill=Ui.B("Line")};Grid.SetRow(r,RowDefinitions.Count-1);Grid.SetColumnSpan(r,headers.Length);Children.Add(r);}
  public void Add(params object[] cells){
   RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});int row=RowDefinitions.Count-1;
   for(int i=0;i<cells.Length&&i<headers.Length;i++){
    UIElement el=cells[i] as UIElement??Ui.T(Convert.ToString(cells[i]),12);
    var fe=el as FrameworkElement;if(fe!=null){fe.Margin=new Thickness(6,8,6,8);fe.VerticalAlignment=VerticalAlignment.Top;}
    Grid.SetRow(el,row);Grid.SetColumn(el,i);Children.Add(el);
   }
   AddLine();
  }
  public void Note(string text){RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});var t=Ui.Small(text);t.Margin=new Thickness(6,10,6,4);Grid.SetRow(t,RowDefinitions.Count-1);Grid.SetColumnSpan(t,headers.Length);Children.Add(t);}
 }
}
