using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DockApp {
 // Icônes de l'explorateur : glyphes Fluent de Windows 11 (repli MDL2 sur Windows 10) et
 // icônes vectorielles de dossiers (jaune bicolore) et de fichiers (pastille de couleur par type).
 static class Icons {
  public static readonly FontFamily Fluent=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
  public const string Add="",Cut="",Copy="",Paste="",Rename="",Delete="",Upload="",Download="",
   Sort="",View="",Tiles="",More="",Back="",Forward="",Up="",Refresh="",Search="",
   Chevron="",ChevronDown="",Details="",Pane="",Open="",Link="",Check="",SelectAll="";
  public static TextBlock Glyph(string g,double size=15){return new TextBlock{Text=g,FontFamily=Fluent,FontSize=size,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};}

  public const string FolderBack="M2,6.5 C2,5.1 3.1,4 4.5,4 L9,4 L11,6 L19.5,6 C20.9,6 22,7.1 22,8.5 L22,17.5 C22,18.9 20.9,20 19.5,20 L4.5,20 C3.1,20 2,18.9 2,17.5 Z";
  public const string FolderFront="M2,9.5 C2,8.1 3.1,7 4.5,7 L19.5,7 C20.9,7 22,8.1 22,9.5 L22,17.5 C22,18.9 20.9,20 19.5,20 L4.5,20 C3.1,20 2,18.9 2,17.5 Z";
  public const string Page="M6.5,2 L14,2 L19.5,7.5 L19.5,19.5 C19.5,20.9 18.4,22 17,22 L6.5,22 C5.1,22 4,20.9 4,19.5 L4,4.5 C4,3.1 5.1,2 6.5,2 Z";
  public const string Fold="M14,2.4 L14,6 C14,6.8 14.7,7.5 15.5,7.5 L19.1,7.5";

  static readonly Dictionary<string,string> Colors=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
   {"py","#3776AB"},{"pyc","#3776AB"},{"js","#D4B106"},{"ts","#3178C6"},{"json","#E8A317"},{"txt","#7A8580"},{"log","#7A8580"},{"md","#4A5568"},
   {"env","#B7791F"},{"ini","#B7791F"},{"cfg","#B7791F"},{"toml","#B7791F"},{"yml","#C2410C"},{"yaml","#C2410C"},{"html","#E34F26"},{"css","#1572B6"},
   {"sh","#3F8F2F"},{"bat","#3F8F2F"},{"ps1","#2563EB"},{"db","#6B46C1"},{"sqlite","#6B46C1"},{"sql","#6B46C1"},{"zip","#8D6E63"},{"gz","#8D6E63"},{"tar","#8D6E63"},
   {"png","#2BA36B"},{"jpg","#2BA36B"},{"jpeg","#2BA36B"},{"gif","#2BA36B"},{"svg","#2BA36B"},{"mp3","#DB2777"},{"wav","#DB2777"},{"lock","#64748B"},{"exe","#334155"}};
  static readonly Dictionary<string,string> Types=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
   {"py",L.T("Script Python","Python script")},{"json",L.T("Fichier JSON","JSON file")},{"txt",L.T("Document texte","Text document")},{"log",L.T("Journal","Log")},{"md",L.T("Document Markdown","Markdown document")},{"env",L.T("Variables d’environnement","Environment variables")},
   {"ini","Configuration"},{"cfg","Configuration"},{"toml",L.T("Configuration TOML","TOML configuration")},{"yml",L.T("Configuration YAML","YAML configuration")},{"yaml",L.T("Configuration YAML","YAML configuration")},{"js",L.T("Script JavaScript","JavaScript script")},
   {"ts",L.T("Script TypeScript","TypeScript script")},{"html",L.T("Page HTML","HTML page")},{"css",L.T("Feuille de style","Stylesheet")},{"sh",L.T("Script shell","Shell script")},{"db",L.T("Base de données","Database")},{"sqlite",L.T("Base de données","Database")},{"sql",L.T("Script SQL","SQL script")},
   {"zip",L.T("Archive ZIP","ZIP archive")},{"gz","Archive"},{"png",L.T("Image PNG","PNG image")},{"jpg",L.T("Image JPEG","JPEG image")},{"jpeg",L.T("Image JPEG","JPEG image")},{"gif",L.T("Image GIF","GIF image")},{"svg",L.T("Image SVG","SVG image")},{"lock",L.T("Fichier de verrou","Lock file")},{"pyc",L.T("Python compilé","Compiled Python")}};

  public static string Extension(string name){
   if(name.StartsWith(".")&&name.IndexOf('.',1)<0)return name.Substring(1); // .env, .gitignore
   int dot=name.LastIndexOf('.');return dot>0?name.Substring(dot+1):"";
  }
  public static Brush ColorOf(string name){string c;var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(Colors.TryGetValue(Extension(name),out c)?c:"#7D8A84"));b.Freeze();return b;}
  public static string TypeOf(string name,bool isFile){
   if(!isFile)return L.T("Dossier de fichiers","File folder");string ext=Extension(name),t;
   return Types.TryGetValue(ext,out t)?t:ext!=""?L.T("Fichier ","File ")+ext.ToUpperInvariant():L.T("Fichier","File");
  }

  // Icône vectorielle (dossier ou fichier) à la taille demandée.
  public static FrameworkElement Item(string name,bool isFile,double size){
   var g=new Grid{Width=24,Height=24};
   if(!isFile){g.Children.Add(new Path{Data=Geometry.Parse(FolderBack),Fill=Ui.Hex("#E3A21A")});g.Children.Add(new Path{Data=Geometry.Parse(FolderFront),Fill=Ui.Hex("#FFC83D")});}
   else{
    g.Children.Add(new Path{Data=Geometry.Parse(Page),Fill=Brushes.White,Stroke=Ui.Hex("#9AA69F"),StrokeThickness=1});
    g.Children.Add(new Path{Data=Geometry.Parse(Fold),Stroke=Ui.Hex("#9AA69F"),StrokeThickness=1});
    g.Children.Add(new Border{Background=ColorOf(name),CornerRadius=new CornerRadius(1.5),Width=11,Height=5,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(6.5,14,0,0)});
   }
   return new Viewbox{Width=size,Height=size,Child=g};
  }

  // Gabarits XAML (listes virtualisées) : mêmes dessins, liés aux propriétés de FxEntry.
  public static string ItemXaml(double size,bool label){
   return "<Viewbox Width='"+size+"' Height='"+size+"'><Grid Width='24' Height='24'>"
    +"<Grid Visibility='{Binding FolderVisibility}'><Path Fill='#E3A21A' Data='"+FolderBack+"'/><Path Fill='#FFC83D' Data='"+FolderFront+"'/></Grid>"
    +"<Grid Visibility='{Binding FileVisibility}'><Path Fill='White' Stroke='#9AA69F' StrokeThickness='1' Data='"+Page+"'/><Path Stroke='#9AA69F' StrokeThickness='1' Data='"+Fold+"'/>"
    +(label?"<Border Background='{Binding ExtBrush}' CornerRadius='1.2' HorizontalAlignment='Left' VerticalAlignment='Top' Margin='5.5,12.5,0,0' Padding='0.6,0,0.6,0'><TextBlock Text='{Binding ExtLabel}' FontSize='3.6' FontWeight='Bold' Foreground='White'/></Border>"
           :"<Border Background='{Binding ExtBrush}' CornerRadius='1.5' Width='11' Height='5' HorizontalAlignment='Left' VerticalAlignment='Top' Margin='6.5,14,0,0'/>")
    +"</Grid></Grid></Viewbox>";
  }
 }
}
