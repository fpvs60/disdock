using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace DockApp {
 public sealed class FxEntry {
  public string Name{get;set;}public string Path{get;set;}public bool IsFile{get;set;}public double Size{get;set;}public double Opacity{get;set;}
  public string Type{get{return Icons.TypeOf(Name,IsFile);}}
  public string SizeLabel{get{return IsFile?ExplorerPanel.SizeText(Size):"";}}
  public Visibility FolderVisibility{get{return IsFile?Visibility.Collapsed:Visibility.Visible;}}
  public Visibility FileVisibility{get{return IsFile?Visibility.Visible:Visibility.Collapsed;}}
  public Brush ExtBrush{get{return Icons.ColorOf(Name);}}
  public string ExtLabel{get{string e=Icons.Extension(Name).ToUpperInvariant();return e.Length>4?e.Substring(0,4):e;}}
 }

 // Explorateur de fichiers du bot : logique historique, présentation inspirée de l'Explorateur Windows 11
 // (barre d'adresse, barre de commandes, volet de navigation, volet Détails, vues Détails / Vignettes).
 sealed class ExplorerPanel {
  readonly BotsView owner;public readonly FrameworkElement Root;MainWindow Main{get{return owner.Main;}}
  string current="",bot="";List<FxEntry> entries=new List<FxEntry>();readonly ObservableCollection<FxEntry> visible=new ObservableCollection<FxEntry>();
  readonly Dictionary<string,List<FxEntry>> cache=new Dictionary<string,List<FxEntry>>();List<string> history=new List<string>{""};int historyAt;int navSeq;
  string sortKey="name";int sortDir=1;bool tiles,localBusy,treeShown=true,detailsShown=true;Clip clipboard;public bool Loaded{get;private set;}
  sealed class Clip{public string Bot;public bool Cut;public List<string> Paths;}
  readonly ListView list=new ListView{SelectionMode=SelectionMode.Extended,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Padding=new Thickness(6,0,6,0)};
  readonly ListBox tileList=new ListBox{SelectionMode=SelectionMode.Extended,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Visibility=Visibility.Collapsed,Padding=new Thickness(8)};
  readonly TreeView tree=new TreeView{BorderThickness=new Thickness(0),Background=Brushes.Transparent,Padding=new Thickness(2,4,2,6)};
  readonly ColumnDefinition treeCol=new ColumnDefinition{Width=new GridLength(230)},detailsCol=new ColumnDefinition{Width=new GridLength(270)};
  readonly GridSplitter splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,Background=Brushes.Transparent,Cursor=Cursors.SizeWE};
  readonly TextBox search=Ui.Input(),address=Ui.Input();readonly TextBlock searchHint=Ui.T("",12.5,"Secondary",false,false);
  readonly StackPanel crumbs=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};readonly Border crumbHost,detailsPane;
  readonly TextBlock emptyText=Ui.T("",13,"Secondary"),selStatus=Ui.Small(L.T("Aucun élément","No item")),clipStatus=Ui.Small(""),progressLabel=Ui.Small("");
  readonly ProgressBar progress=new ProgressBar{Height=4,Width=180,Margin=new Thickness(0,0,10,0)};readonly Border progressRow;readonly ContentControl details=new ContentControl();
  readonly Button bNew,bCut,bCopy,bPaste,bRename,bDelete,bImport,bDownload,bSort,bView,bMore,bDetails,bBack,bForward,bUp,bRefresh,bListMode,bTileMode;
  Point dragStart;bool dragArmed;bool suppressTree;

  public ExplorerPanel(BotsView o){
   owner=o;
   // ---------- Ligne d'adresse ----------
   bBack=Round(Icons.Back,Back,L.T("Précédent (Alt+Gauche)","Back (Alt+Left)"));bForward=Round(Icons.Forward,Forward,L.T("Suivant (Alt+Droite)","Forward (Alt+Right)"));
   bUp=Round(Icons.Up,()=>Navigate(Parent(current),"push",false),L.T("Dossier parent (Retour arrière)","Parent folder (Backspace)"));bRefresh=Round(Icons.Refresh,async()=>{cache.Clear();await Navigate(current,"keep",false);},L.T("Actualiser (F5)","Refresh (F5)"));
   address.Visibility=Visibility.Collapsed;address.BorderThickness=new Thickness(0);
   address.KeyDown+=async(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;await Ui.Run(()=>Navigate(address.Text,"push",false));}else if(e.Key==Key.Escape){e.Handled=true;EndEdit();}};
   address.LostKeyboardFocus+=(s,e)=>EndEdit();
   var crumbScroll=new ScrollViewer{Content=crumbs,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
   var addrGrid=new Grid();addrGrid.Children.Add(crumbScroll);addrGrid.Children.Add(address);
   crumbHost=new Border{Background=Ui.B("Panel"),BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),Padding=new Thickness(8,0,4,0),Height=34,Child=addrGrid,Cursor=Cursors.IBeam,ToolTip=L.T("Cliquer pour saisir une adresse (Ctrl+L)","Click to type an address (Ctrl+L)")};
   crumbHost.MouseLeftButtonUp+=(s,e)=>{if(Ancestor<Button>(e.OriginalSource as DependencyObject)==null)EditAddress();};
   var searchBox=new Grid{Width=260};search.Padding=new Thickness(30,5,8,5);searchBox.Children.Add(search);
   var sIcon=Icons.Glyph(Icons.Search,13);sIcon.HorizontalAlignment=HorizontalAlignment.Left;sIcon.Margin=new Thickness(10,0,0,0);sIcon.Foreground=Ui.B("Secondary");sIcon.IsHitTestVisible=false;searchBox.Children.Add(sIcon);
   searchHint.Margin=new Thickness(31,0,0,0);searchHint.VerticalAlignment=VerticalAlignment.Center;searchHint.IsHitTestVisible=false;searchBox.Children.Add(searchHint);
   search.TextChanged+=(s,e)=>{searchHint.Visibility=search.Text==""?Visibility.Visible:Visibility.Collapsed;RefreshView();};
   var nav=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,8,0)};foreach(var b in new[]{bBack,bForward,bUp,bRefresh})nav.Children.Add(b);
   var addrRow=new DockPanel{Margin=new Thickness(12,10,12,6)};DockPanel.SetDock(nav,Dock.Left);addrRow.Children.Add(nav);searchBox.Margin=new Thickness(10,0,0,0);DockPanel.SetDock(searchBox,Dock.Right);addrRow.Children.Add(searchBox);addrRow.Children.Add(crumbHost);
   // ---------- Barre de commandes ----------
   bNew=Cmd(Icons.Add,L.T("Nouveau","New"),null,L.T("Créer un dossier, un fichier ou importer","Create a folder, a file or import"),true);bNew.Click+=(s,e)=>DropDown(bNew,NewMenu());
   bCut=Cmd(Icons.Cut,null,()=>{Copy(true,null);return Task.FromResult(0);},L.T("Couper (Ctrl+X)","Cut (Ctrl+X)"));bCopy=Cmd(Icons.Copy,null,()=>{Copy(false,null);return Task.FromResult(0);},L.T("Copier (Ctrl+C)","Copy (Ctrl+C)"));
   bPaste=Cmd(Icons.Paste,null,()=>Paste(current,clipboard),L.T("Coller (Ctrl+V)","Paste (Ctrl+V)"));bRename=Cmd(Icons.Rename,null,()=>Rename(null),L.T("Renommer (F2)","Rename (F2)"));bDelete=Cmd(Icons.Delete,null,()=>Remove(null),L.T("Supprimer (Suppr)","Delete (Del)"));
   bImport=Cmd(Icons.Upload,L.T("Importer","Import"),Import,L.T("Importer des fichiers depuis ce PC","Import files from this PC"));bDownload=Cmd(Icons.Download,L.T("Télécharger","Download"),Download,L.T("Télécharger le fichier sélectionné","Download the selected file"));
   bSort=Cmd(Icons.Sort,L.T("Trier","Sort"),null,L.T("Trier les éléments","Sort items"),true);bSort.Click+=(s,e)=>DropDown(bSort,SortMenu());
   bView=Cmd(Icons.View,L.T("Afficher","View"),null,L.T("Disposition et volets","Layout and panes"),true);bView.Click+=(s,e)=>DropDown(bView,ViewMenu());
   bMore=Cmd(Icons.More,null,null,L.T("Voir plus","See more"));bMore.Click+=(s,e)=>DropDown(bMore,MoreMenu());
   bDetails=Cmd(Icons.Details,L.T("Détails","Details"),()=>{detailsShown=!detailsShown;ApplyPanes();return Task.FromResult(0);},L.T("Afficher ou masquer le volet Détails","Show or hide the Details pane"));
   var cmdLeft=new StackPanel{Orientation=Orientation.Horizontal};foreach(var x in new UIElement[]{bNew,Sep(),bCut,bCopy,bPaste,bRename,bDelete,Sep(),bImport,bDownload,Sep(),bSort,bView,Sep(),bMore})cmdLeft.Children.Add(x);
   var cmdScroll=new ScrollViewer{Content=cmdLeft,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
   var cmdRow=new DockPanel{Margin=new Thickness(10,0,10,6)};DockPanel.SetDock(bDetails,Dock.Right);cmdRow.Children.Add(bDetails);cmdRow.Children.Add(cmdScroll);
   progressRow=new Border{Padding=new Thickness(14,0,14,6),Visibility=Visibility.Collapsed,Child=Ui.Row(progress,progressLabel)};
   // ---------- Vue Détails (liste virtualisée) ----------
   list.Resources.Add(typeof(ListViewItem),(Style)XamlReader.Parse(RowStyle));
   list.Resources.Add(typeof(GridViewColumnHeader),(Style)XamlReader.Parse(HeaderStyle));
   var gv=new GridView();
   gv.Columns.Add(Column(L.T("Nom","Name"),"name",360,"<StackPanel Orientation='Horizontal' Opacity='{Binding Opacity}'><ContentControl Margin='0,0,10,0' VerticalAlignment='Center'>"+Icons.ItemXaml(20,false)+"</ContentControl><TextBlock Text='{Binding Name}' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' Foreground='#182B2A'/></StackPanel>"));
   gv.Columns.Add(Column("Type","type",190,"<TextBlock Text='{Binding Type}' Foreground='#66756F' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>"));
   gv.Columns.Add(Column(L.T("Taille","Size"),"size",110,"<TextBlock Text='{Binding SizeLabel}' Foreground='#66756F' VerticalAlignment='Center'/>"));
   list.View=gv;list.ItemsSource=visible;VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
   list.AddHandler(GridViewColumnHeader.ClickEvent,new RoutedEventHandler(HeaderClick));
   // Colonnes adaptées à la largeur : Nom prend la place restante, Type se réduit sur écran étroit.
   list.SizeChanged+=(s,e)=>{double avail=list.ActualWidth-36;if(avail<=0)return;var c=gv.Columns;
    c[2].Width=96;c[1].Width=Math.Max(110,Math.Min(190,avail*0.3));c[0].Width=Math.Max(160,avail-c[1].Width-c[2].Width);};
   // ---------- Vue Vignettes ----------
   tileList.Resources.Add(typeof(ListBoxItem),(Style)XamlReader.Parse(TileStyle));
   tileList.ItemsPanel=(ItemsPanelTemplate)XamlReader.Parse("<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><WrapPanel/></ItemsPanelTemplate>");
   tileList.ItemTemplate=(DataTemplate)XamlReader.Parse("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><StackPanel Width='108' Opacity='{Binding Opacity}'><ContentControl HorizontalAlignment='Center' Margin='0,6,0,6'>"+Icons.ItemXaml(56,true)+"</ContentControl><TextBlock Text='{Binding Name}' TextAlignment='Center' TextWrapping='Wrap' MaxHeight='36' TextTrimming='CharacterEllipsis' FontSize='12' Foreground='#182B2A'/></StackPanel></DataTemplate>");
   ScrollViewer.SetHorizontalScrollBarVisibility(tileList,ScrollBarVisibility.Disabled);
   foreach(var sel in new Selector[]{list,tileList}){
    var s=sel;s.SelectionChanged+=(x,e)=>{Toolbar();RenderDetails();};
    s.MouseDoubleClick+=async(x,e)=>{var item=ItemAt(e.OriginalSource);if(item!=null)await Ui.Run(()=>Open(item));};
    s.PreviewMouseLeftButtonDown+=(x,e)=>{dragStart=e.GetPosition(null);dragArmed=ItemAt(e.OriginalSource)!=null;};
    s.PreviewMouseMove+=(x,e)=>{if(!dragArmed||e.LeftButton!=MouseButtonState.Pressed||Busy())return;var p=e.GetPosition(null);if(Math.Abs(p.X-dragStart.X)<6&&Math.Abs(p.Y-dragStart.Y)<6)return;dragArmed=false;var items=Selected();if(items.Count==0)return;DragDrop.DoDragDrop(s,new DataObject("application/x-disdock-files",Json.Encode(new{bot=bot,paths=items.Select(i=>i.Path).ToArray()})),DragDropEffects.Copy|DragDropEffects.Move);};
    s.AllowDrop=true;s.DragOver+=(x,e)=>DragOver(e,FolderTarget(e.OriginalSource));s.Drop+=(x,e)=>Drop(e,FolderTarget(e.OriginalSource));
    // Clic droit sur un élément non sélectionné : il devient la sélection (comme l'Explorateur Windows).
    s.ContextMenuOpening+=(x,e)=>{var item=ItemAt(e.OriginalSource);if(item!=null&&!Selected().Contains(item))s.SelectedItem=item;s.ContextMenu=Menu(item==null?new List<FxEntry>():Selected());};
   }
   // ---------- Volet de navigation ----------
   tree.Resources.Add(SystemColors.HighlightBrushKey,Ui.Hex("#E2EFE7"));tree.Resources.Add(SystemColors.HighlightTextBrushKey,Ui.B("Text"));
   tree.Resources.Add(SystemColors.InactiveSelectionHighlightBrushKey,Ui.Hex("#EEF3EF"));tree.Resources.Add(SystemColors.InactiveSelectionHighlightTextBrushKey,Ui.B("Text"));
   tree.SelectedItemChanged+=async(s,e)=>{var t=tree.SelectedItem as TreeViewItem;if(t!=null&&!suppressTree)await Ui.Run(()=>Navigate((string)t.Tag,"push",false));};
   tree.AllowDrop=true;tree.DragOver+=(s,e)=>DragOver(e,TreeTarget(e.OriginalSource));tree.Drop+=(s,e)=>Drop(e,TreeTarget(e.OriginalSource));
   var treeScroll=new ScrollViewer{Content=tree,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
   var navPane=new DockPanel{Background=Ui.Hex("#FAFAF7")};var navTitle=Ui.T(L.T("Ce bot","This bot"),11,"Secondary",true,false);navTitle.Margin=new Thickness(14,10,8,4);DockPanel.SetDock(navTitle,Dock.Top);navPane.Children.Add(navTitle);navPane.Children.Add(treeScroll);
   // ---------- Contenu + volet Détails ----------
   var listHost=new Grid();listHost.Children.Add(list);listHost.Children.Add(tileList);emptyText.HorizontalAlignment=HorizontalAlignment.Center;emptyText.VerticalAlignment=VerticalAlignment.Top;emptyText.Margin=new Thickness(0,60,0,0);emptyText.IsHitTestVisible=false;listHost.Children.Add(emptyText);
   listHost.Background=Ui.B("Panel");
   detailsPane=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(1,0,0,0),Background=Ui.Hex("#FAFAF7"),Padding=new Thickness(18,16,18,16),Child=new ScrollViewer{Content=details,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
   var body=new Grid();body.ColumnDefinitions.Add(treeCol);body.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});body.ColumnDefinitions.Add(new ColumnDefinition());body.ColumnDefinitions.Add(detailsCol);
   var navBorder=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,0,1,0),Child=navPane};
   body.Children.Add(navBorder);Grid.SetColumn(splitter,1);body.Children.Add(splitter);Grid.SetColumn(listHost,2);body.Children.Add(listHost);Grid.SetColumn(detailsPane,3);body.Children.Add(detailsPane);
   // ---------- Barre d'état ----------
   bListMode=Round(Icons.View,()=>{SetTiles(false);return Task.FromResult(0);},L.T("Détails : liste avec colonnes","Details: list with columns"));bTileMode=Round(Icons.Tiles,()=>{SetTiles(true);return Task.FromResult(0);},L.T("Vignettes : grandes icônes","Tiles: large icons"));
   bListMode.Width=bListMode.Height=bTileMode.Width=bTileMode.Height=26;
   var modes=new StackPanel{Orientation=Orientation.Horizontal};modes.Children.Add(bListMode);modes.Children.Add(bTileMode);
   var statusLeft=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};statusLeft.Children.Add(selStatus);clipStatus.Margin=new Thickness(16,0,0,0);statusLeft.Children.Add(clipStatus);
   var statusBar=new DockPanel{Margin=new Thickness(14,4,10,4)};DockPanel.SetDock(modes,Dock.Right);statusBar.Children.Add(modes);statusBar.Children.Add(statusLeft);
   var statusBorder=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,1,0,0),Child=statusBar};
   var top=Ui.Stack(0,addrRow,cmdRow,progressRow);var topBorder=new Border{BorderBrush=Ui.B("Line"),BorderThickness=new Thickness(0,0,0,1),Background=Ui.Hex("#FAFAF7"),Child=top};
   var layout=new DockPanel{MinHeight=420};DockPanel.SetDock(topBorder,Dock.Top);DockPanel.SetDock(statusBorder,Dock.Bottom);
   layout.Children.Add(topBorder);layout.Children.Add(statusBorder);layout.Children.Add(body);
   layout.PreviewKeyDown+=KeyDown;layout.Focusable=true;
   layout.SizeChanged+=(s,e)=>ApplyPanes();
   Root=layout;Crumbs();Toolbar();RenderDetails();ApplyPanes();
  }

  // ---------- Styles (gabarits XAML) ----------
  const string Ns="xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
  static readonly string RowStyle="<Style "+Ns+" TargetType='ListViewItem'><Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListViewItem'>"
   +"<Border x:Name='b' CornerRadius='6' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' Margin='0,1' MinHeight='32'><GridViewRowPresenter VerticalAlignment='Center' Columns='{TemplateBinding GridView.ColumnCollection}' Content='{TemplateBinding Content}'/></Border>"
   +"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#F2F5F1'/></Trigger>"
   +"<Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='#E2EFE7'/><Setter TargetName='b' Property='BorderBrush' Value='#C9DFD1'/></Trigger></ControlTemplate.Triggers>"
   +"</ControlTemplate></Setter.Value></Setter></Style>";
  static readonly string TileStyle="<Style "+Ns+" TargetType='ListBoxItem'><Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>"
   +"<Border x:Name='b' CornerRadius='8' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' Margin='3' Padding='6,6,6,8'><ContentPresenter/></Border>"
   +"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#F2F5F1'/></Trigger>"
   +"<Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='#E2EFE7'/><Setter TargetName='b' Property='BorderBrush' Value='#C9DFD1'/></Trigger></ControlTemplate.Triggers>"
   +"</ControlTemplate></Setter.Value></Setter></Style>";
  static readonly string HeaderStyle="<Style "+Ns+" TargetType='GridViewColumnHeader'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='GridViewColumnHeader'>"
   +"<Grid><Border x:Name='b' Background='Transparent' BorderBrush='#E2E8E2' BorderThickness='0,0,0,1' Padding='10,8,10,7'><ContentPresenter HorizontalAlignment='Left' VerticalAlignment='Center' TextBlock.Foreground='#66756F' TextBlock.FontSize='12'/></Border>"
   +"<Thumb x:Name='PART_HeaderGripper' HorizontalAlignment='Right' Width='8' Margin='0,0,-4,0' Cursor='SizeWE'><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='Transparent'><Rectangle Width='1' Margin='0,8' Fill='#E2E8E2'/></Border></ControlTemplate></Thumb.Template></Thumb></Grid>"
   +"<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#F2F5F1'/></Trigger></ControlTemplate.Triggers>"
   +"</ControlTemplate></Setter.Value></Setter></Style>";

  // ---------- Fabriques de boutons ----------
  Button Round(string glyph,Func<Task> fn,string tip){
   var b=new Button{Content=Icons.Glyph(glyph,13),Style=Ui.S("DkFlat"),Width=34,Height=34,MinHeight=0,Padding=new Thickness(0),ToolTip=tip,BorderThickness=new Thickness(0)};
   b.Click+=async(s,e)=>await Ui.Run(fn);return b;
  }
  Button Cmd(string glyph,string label,Func<Task> fn,string tip,bool dropDown=false){
   var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(Icons.Glyph(glyph,15));
   if(label!=null){var t=new TextBlock{Text=label,Margin=new Thickness(7,0,0,0),VerticalAlignment=VerticalAlignment.Center};row.Children.Add(t);}
   if(dropDown){var d=Icons.Glyph(Icons.ChevronDown,9);d.Margin=new Thickness(6,1,0,0);row.Children.Add(d);}
   var b=new Button{Content=row,Style=Ui.S("DkFlat"),Height=34,MinHeight=0,Padding=new Thickness(label==null?9:10,0,label==null?9:10,0),Margin=new Thickness(0,0,2,0),ToolTip=tip};
   if(fn!=null)b.Click+=async(s,e)=>await Ui.Run(fn);return b;
  }
  static UIElement Sep(){return new Border{Width=1,Height=22,Background=Ui.B("Line"),Margin=new Thickness(6,0,6,0),VerticalAlignment=VerticalAlignment.Center};}
  static void DropDown(Button anchor,ContextMenu menu){menu.PlacementTarget=anchor;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;}
  static MenuItem Item(string glyph,string label,string key,Func<Task> fn,bool enabled=true,bool check=false){
   var mi=new MenuItem{Header=label,InputGestureText=key??"",IsEnabled=enabled,Icon=glyph==null?null:Icons.Glyph(glyph,13),IsCheckable=false,IsChecked=check,Padding=new Thickness(6,5,6,5)};
   mi.Click+=async(s,e)=>await Ui.Run(fn);return mi;
  }
  GridViewColumn Column(string header,string key,double width,string template){
   var h=new GridViewColumnHeader{Content=header,Tag=key};
   return new GridViewColumn{Header=h,Width=width,CellTemplate=(DataTemplate)XamlReader.Parse("<DataTemplate "+Ns+">"+template+"</DataTemplate>")};
  }
  static T Ancestor<T>(DependencyObject d) where T:DependencyObject{while(d!=null){var t=d as T;if(t!=null)return t;d=d is Visual||d is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(d):LogicalTreeHelper.GetParent(d);}return null;}

  // ---------- Outils ----------
  public static string SizeText(double n){if(n<1024)return Ui.Num(n,0)+L.T(" o"," B");if(n<1048576)return Ui.Num(n/1024,1)+L.T(" Kio"," KiB");if(n<1073741824)return Ui.Num(n/1048576,1)+L.T(" Mio"," MiB");return Ui.Num(n/1073741824,2)+L.T(" Gio"," GiB");}
  static string Parent(string p){return p.Contains("/")?p.Substring(0,p.LastIndexOf('/')):"";}
  static string Join(string p,string n){return p==""?n:p+"/"+n;}
  static string Leaf(string p){return p==""?L.T("Ce bot","This bot"):p.Substring(p.LastIndexOf('/')+1);}
  // Main est null tant que la vue n'est pas rattachée à la fenêtre (construction).
  bool Active(){return Main!=null&&Json.Bool(Main.S,"apiReady");}
  bool Busy(){return localBusy||(Main!=null&&Json.Bool(Main.S,"fileBusy"));}
  List<FxEntry> Selected(){var s=tiles?tileList.SelectedItems:list.SelectedItems;return s.Cast<FxEntry>().ToList();}
  static FxEntry ItemAt(object source){var d=source as DependencyObject;while(d!=null){var fe=d as FrameworkElement;if(fe!=null&&(fe is ListViewItem||fe is ListBoxItem))return fe.DataContext as FxEntry;d=d is Visual?VisualTreeHelper.GetParent(d):null;}return null;}
  string FolderTarget(object source){var item=ItemAt(source);return item!=null?(item.IsFile?null:item.Path):current;}
  static string TreeTarget(object source){var t=Ancestor<TreeViewItem>(source as DependencyObject);return t==null?null:(string)t.Tag;}

  // ---------- État ----------
  public void Reset(string id){
   bot=id;navSeq++;current="";entries=new List<FxEntry>();visible.Clear();clipboard=null;cache.Clear();history=new List<string>{""};historyAt=0;Loaded=false;search.Text="";
   RefreshView();RenderTree();Crumbs();
  }
  public void Invalidate(){cache.Clear();}
  public Task Load(string target){return Navigate(target,"keep",false);}
  public void Update(object s){
   bool fb=Json.Bool(s,"fileBusy");var op=Json.Get(s,"fileOperation");progressRow.Visibility=fb?Visibility.Visible:Visibility.Collapsed;
   double total=Json.Num(op,"total"),done=Json.Num(op,"done");progress.IsIndeterminate=total<=0;if(total>0){progress.Maximum=total;progress.Value=done;}
   progressLabel.Text=fb?(total>0?done+" / "+total+" · ":"")+(Json.Str(op,"label")==""?L.T("Opération en cours…","Operation running…"):Json.Str(op,"label")):"";
   Toolbar();
  }
  void Toolbar(){
   var sel=Selected();int n=sel.Count;bool locked=Busy()||!Active();
   bCut.IsEnabled=bCopy.IsEnabled=bDelete.IsEnabled=!locked&&n>0;bRename.IsEnabled=!locked&&n==1;bPaste.IsEnabled=!locked&&clipboard!=null&&clipboard.Bot==bot;
   bDownload.IsEnabled=!locked&&n==1&&sel[0].IsFile;bNew.IsEnabled=bImport.IsEnabled=!locked;
   bBack.IsEnabled=!locked&&historyAt>0;bForward.IsEnabled=!locked&&historyAt<history.Count-1;bUp.IsEnabled=!locked&&current!="";bRefresh.IsEnabled=!locked;
   selStatus.Text=visible.Count+L.T(" élément"+(visible.Count>1?"s":"")," item"+(visible.Count>1?"s":""))+(n>0?"   |   "+n+L.T(" élément"+(n>1?"s":"")+" sélectionné"+(n>1?"s":"")," selected")+(sel.All(x=>x.IsFile)?"  "+SizeText(sel.Sum(x=>x.Size)):""):"");
   clipStatus.Text=clipboard!=null?clipboard.Paths.Count+L.T(" élément"+(clipboard.Paths.Count>1?"s":"")+" à "," item"+(clipboard.Paths.Count>1?"s":"")+" to ")+(clipboard.Cut?L.T("déplacer","move"):L.T("copier","copy")):"";
   bListMode.Background=tiles?Brushes.Transparent:Ui.B("Soft");bTileMode.Background=tiles?Ui.B("Soft"):Brushes.Transparent;
   searchHint.Text=L.T("Rechercher dans ","Search in ")+Leaf(current);
  }
  void RefreshView(){
   string q=search.Text.ToLowerInvariant();
   var items=entries.Where(i=>i.Name.ToLowerInvariant().Contains(q)).ToList();
   items.Sort((a,b)=>{if(a.IsFile!=b.IsFile)return a.IsFile?1:-1;int v=sortKey=="size"?a.Size.CompareTo(b.Size):sortKey=="type"?string.Compare(a.Type,b.Type,StringComparison.CurrentCulture):Natural(a.Name,b.Name);return sortDir*v;});
   foreach(var i in items)i.Opacity=clipboard!=null&&clipboard.Cut&&clipboard.Paths.Contains(i.Path)?0.5:1;
   visible.Clear();foreach(var i in items)visible.Add(i);
   foreach(GridViewColumn c in ((GridView)list.View).Columns){var h=(GridViewColumnHeader)c.Header;string k=(string)h.Tag;string label=k=="name"?L.T("Nom","Name"):k=="type"?"Type":L.T("Taille","Size");h.Content=label+(k==sortKey?(sortDir==1?"   ˄":"   ˅"):"");}
   RenderList();Toolbar();RenderDetails();
  }
  static int Natural(string a,string b){return string.Compare(a,b,CultureInfo.GetCultureInfo("fr-FR"),CompareOptions.IgnoreCase|CompareOptions.IgnoreNonSpace|CompareOptions.StringSort);}
  void RenderList(){
   list.Visibility=tiles?Visibility.Collapsed:Visibility.Visible;tileList.Visibility=tiles?Visibility.Visible:Visibility.Collapsed;
   if(tiles)tileList.ItemsSource=visible.Take(500).ToList();
   emptyText.Text=entries.Count==0?(Loaded?L.T("Ce dossier est vide.","This folder is empty."):""):visible.Count==0?L.T("Aucun élément ne correspond à la recherche.","No item matches the search."):visible.Count>500&&tiles?L.T("Affichage des 500 premières vignettes. Utilisez la recherche ou la vue Détails.","Showing the first 500 tiles. Use search or the Details view."):"";
   emptyText.VerticalAlignment=visible.Count>500&&tiles?VerticalAlignment.Bottom:VerticalAlignment.Top;
  }
  void HeaderClick(object sender,RoutedEventArgs e){var h=e.OriginalSource as GridViewColumnHeader;if(h==null||h.Tag==null)return;SortBy((string)h.Tag,sortKey==(string)h.Tag?-sortDir:1);}
  void SortBy(string key,int dir){sortKey=key;sortDir=dir;RefreshView();}
  void ApplyPanes(){
   double w=Root==null?1200:((FrameworkElement)Root).ActualWidth;bool roomDetails=w<=0||w>=980,roomTree=w<=0||w>=640;
   treeCol.Width=treeShown&&roomTree?new GridLength(230):new GridLength(0);splitter.Visibility=treeShown&&roomTree?Visibility.Visible:Visibility.Collapsed;
   detailsCol.Width=detailsShown&&roomDetails?new GridLength(270):new GridLength(0);detailsPane.Visibility=detailsShown&&roomDetails?Visibility.Visible:Visibility.Collapsed;
   bDetails.Background=detailsShown&&roomDetails?Ui.B("Soft"):Brushes.Transparent;bDetails.Visibility=roomDetails?Visibility.Visible:Visibility.Collapsed;
  }
  internal void SetTiles(bool on){tiles=on;RenderList();Toolbar();}

  // ---------- Volet Détails ----------
  void RenderDetails(){
   if(detailsPane==null)return;var sel=Selected();var box=new StackPanel();
   Action<string,string> prop=(k,v)=>{var p=Ui.Stack(1,Ui.Small(k),Ui.T(v,12.5));p.Margin=new Thickness(0,0,0,12);box.Children.Add(p);};
   if(sel.Count==1){
    var it=sel[0];var icon=Icons.Item(it.Name,it.IsFile,72);icon.HorizontalAlignment=HorizontalAlignment.Left;icon.Margin=new Thickness(0,4,0,12);box.Children.Add(icon);
    var nm=Ui.T(it.Name,15,"Text",true);nm.Margin=new Thickness(0,0,0,14);box.Children.Add(nm);
    prop("Type",it.Type);if(it.IsFile)prop(L.T("Taille","Size"),SizeText(it.Size)+" ("+Ui.Num(it.Size,0)+L.T(" octets)"," bytes)"));prop(L.T("Emplacement","Location"),"/"+Parent(it.Path));
    var acts=new WrapPanel();
    acts.Children.Add(Small(Icons.Open,L.T("Ouvrir","Open"),()=>Open(it)));
    if(it.IsFile)acts.Children.Add(Small(Icons.Download,L.T("Télécharger","Download"),()=>Main.Call("download",new Dictionary<string,object>{{"path",it.Path}})));
    acts.Children.Add(Small(Icons.Link,L.T("Copier le chemin","Copy path"),()=>Main.Call("copyPath",new Dictionary<string,object>{{"path","/"+it.Path}})));
    box.Children.Add(acts);
   }else if(sel.Count>1){
    var files=sel.Where(x=>x.IsFile).ToList();
    var stack=new Grid{Width=72,Height=72,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,4,0,12)};
    var back=Icons.Item(sel[1].Name,sel[1].IsFile,56);back.Margin=new Thickness(14,0,0,14);back.Opacity=0.6;var front=Icons.Item(sel[0].Name,sel[0].IsFile,56);front.Margin=new Thickness(0,14,14,0);stack.Children.Add(back);stack.Children.Add(front);box.Children.Add(stack);
    var t=Ui.T(sel.Count+L.T(" éléments sélectionnés"," items selected"),15,"Text",true);t.Margin=new Thickness(0,0,0,14);box.Children.Add(t);
    prop(L.T("Contenu","Content"),sel.Count(x=>!x.IsFile)+L.T(" dossier(s) · "," folder(s) · ")+files.Count+L.T(" fichier(s)"," file(s)"));if(files.Count>0)prop(L.T("Taille des fichiers","Files size"),SizeText(files.Sum(x=>x.Size)));
   }else{
    var icon=Icons.Item("",false,72);icon.HorizontalAlignment=HorizontalAlignment.Left;icon.Margin=new Thickness(0,4,0,12);box.Children.Add(icon);
    var t=Ui.T(Leaf(current),15,"Text",true);t.Margin=new Thickness(0,0,0,14);box.Children.Add(t);
    var files=entries.Where(x=>x.IsFile).ToList();
    prop(L.T("Contenu","Content"),entries.Count(x=>!x.IsFile)+L.T(" dossier(s) · "," folder(s) · ")+files.Count+L.T(" fichier(s)"," file(s)"));prop(L.T("Taille des fichiers","Files size"),SizeText(files.Sum(x=>x.Size)));prop(L.T("Emplacement","Location"),"/"+current);
    box.Children.Add(Ui.Small(L.T("Sélectionnez un élément pour afficher ses propriétés.","Select an item to see its properties.")));
   }
   details.Content=box;
  }
  Button Small(string glyph,string label,Func<Task> fn){var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(Icons.Glyph(glyph,12));row.Children.Add(new TextBlock{Text=label,Margin=new Thickness(6,0,0,0),FontSize=12});
   var b=new Button{Content=row,Style=Ui.S("DkButton"),MinHeight=30,Padding=new Thickness(9,3,9,3),Margin=new Thickness(0,0,6,6)};b.Click+=async(s,e)=>await Ui.Run(fn);return b;}

  // ---------- Navigation ----------
  void Crumbs(){
   crumbs.Children.Clear();
   var home=Icons.Item("",false,16);home.Margin=new Thickness(0,0,6,0);crumbs.Children.Add(home);
   Action<string,string> add=(label,path)=>{var b=new Button{Content=label,Style=Ui.S("DkText"),Foreground=Ui.B("Text"),FontSize=12.5,Padding=new Thickness(5,3,5,3)};b.Click+=async(s,e)=>await Ui.Run(()=>Navigate(path,"push",false));crumbs.Children.Add(b);};
   Action chevron=()=>{var c=Icons.Glyph(Icons.Chevron,9);c.Foreground=Ui.B("Secondary");c.Margin=new Thickness(2,1,2,0);crumbs.Children.Add(c);};
   add(L.T("Ce bot","This bot"),"");string p="";
   foreach(var part in current.Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries)){chevron();p=Join(p,part);add(part,p);}
  }
  void EditAddress(){address.Text="/"+current;address.Visibility=Visibility.Visible;address.Focus();address.SelectAll();}
  void EndEdit(){address.Visibility=Visibility.Collapsed;}
  async Task Navigate(string target,string mode,bool force){
   if(Busy()&&!force)throw new Exception(L.T("Attendez la fin de l’opération en cours.","Wait for the current operation to finish."));
   int token=++navSeq;string expected=bot;emptyText.Text=L.T("Chargement…","Loading…");
   try{
    var data=await Main.Call("files",new Dictionary<string,object>{{"folder",target}});if(token!=navSeq||expected!=bot)return;
    current=Json.Str(data,"folder");entries=Json.Array(Json.Get(data,"items")).Select(x=>new FxEntry{Name=Json.Str(x,"name"),IsFile=Json.Bool(x,"isFile"),Size=Json.Num(x,"size"),Path=Join(current,Json.Str(x,"name")),Opacity=1}).ToList();
    cache[current]=entries;Loaded=true;EndEdit();
    if(mode=="push"&&history[historyAt]!=current){history=history.Take(historyAt+1).ToList();history.Add(current);historyAt=history.Count-1;}
    RefreshView();Crumbs();RenderTree();
   }catch(Exception ex){if(token==navSeq)emptyText.Text=L.T("Chargement impossible : ","Loading failed: ")+ex.Message;throw;}
  }
  async Task Back(){if(historyAt>0){int at=historyAt-1;await Navigate(history[at],"keep",false);historyAt=at;Toolbar();}}
  async Task Forward(){if(historyAt<history.Count-1){int at=historyAt+1;await Navigate(history[at],"keep",false);historyAt=at;Toolbar();}}
  async Task Open(FxEntry item){if(Busy())return;if(item.IsFile)await owner.OpenEditor(item.Path,false);else await Navigate(item.Path,"push",false);}

  // ---------- Volet de navigation (chargé à la demande) ----------
  void RenderTree(){
   suppressTree=true;
   try{
    var expanded=new HashSet<string>();foreach(var t in AllTreeItems(tree.Items))if(t.IsExpanded)expanded.Add((string)t.Tag);expanded.Add("");
    for(string p=current;;p=Parent(p)){expanded.Add(p);if(p=="")break;}
    tree.Items.Clear();var root=TreeNode(L.T("Ce bot","This bot"),"",expanded);tree.Items.Add(root);
    foreach(var t in AllTreeItems(tree.Items))if((string)t.Tag==current){t.IsSelected=true;break;}
   }finally{suppressTree=false;}
  }
  static IEnumerable<TreeViewItem> AllTreeItems(ItemCollection items){foreach(var o in items){var t=o as TreeViewItem;if(t==null)continue;yield return t;foreach(var c in AllTreeItems(t.Items))yield return c;}}
  TreeViewItem TreeNode(string name,string path,HashSet<string> expanded){
   var head=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,3,6,3)};var ic=Icons.Item("",false,16);ic.Margin=new Thickness(0,0,8,0);head.Children.Add(ic);
   head.Children.Add(new TextBlock{Text=name,FontSize=12.5,FontWeight=path==""?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center});
   var t=new TreeViewItem{Header=head,Tag=path,ToolTip="/"+path,Foreground=Ui.B("Text")};
   List<FxEntry> children;
   if(cache.TryGetValue(path,out children)){foreach(var c in children.Where(x=>!x.IsFile))t.Items.Add(TreeNode(c.Name,c.Path,expanded));t.IsExpanded=expanded.Contains(path);}
   else t.Items.Add(new TreeViewItem{Header=Ui.Small(L.T("Chargement…","Loading…"))}); // marqueur : chargé à l'ouverture
   t.Expanded+=async(s,e)=>{if(e.OriginalSource!=t)return;if(!cache.ContainsKey(path))await Ui.Run(async()=>{string expected=bot;var data=await Main.Call("files",new Dictionary<string,object>{{"folder",path}});if(bot!=expected)return;cache[path]=Json.Array(Json.Get(data,"items")).Select(x=>new FxEntry{Name=Json.Str(x,"name"),IsFile=Json.Bool(x,"isFile"),Size=Json.Num(x,"size"),Path=Join(path,Json.Str(x,"name")),Opacity=1}).ToList();var ex=new HashSet<string>(AllTreeItems(tree.Items).Where(i=>i.IsExpanded).Select(i=>(string)i.Tag));ex.Add(path);suppressTree=true;try{t.Items.Clear();foreach(var c in cache[path].Where(x=>!x.IsFile))t.Items.Add(TreeNode(c.Name,c.Path,ex));}finally{suppressTree=false;}});};
   return t;
  }

  // ---------- Menus ----------
  ContextMenu NewMenu(){var m=new ContextMenu();m.Items.Add(Item(null,L.T("Dossier","Folder"),null,NewFolder,!Busy()&&Active()));m.Items.Add(Item(null,L.T("Fichier texte","Text file"),null,NewFile,!Busy()&&Active()));m.Items.Add(new Separator());m.Items.Add(Item(Icons.Upload,L.T("Importer depuis ce PC…","Import from this PC…"),null,Import,!Busy()&&Active()));return m;}
  ContextMenu SortMenu(){var m=new ContextMenu();
   foreach(var k in new[]{new[]{"name",L.T("Nom","Name")},new[]{"type","Type"},new[]{"size",L.T("Taille","Size")}}){string key=k[0];m.Items.Add(Item(sortKey==key?Icons.Check:null,k[1],null,()=>{SortBy(key,sortDir);return Task.FromResult(0);}));}
   m.Items.Add(new Separator());m.Items.Add(Item(sortDir==1?Icons.Check:null,L.T("Croissant","Ascending"),null,()=>{SortBy(sortKey,1);return Task.FromResult(0);}));m.Items.Add(Item(sortDir==-1?Icons.Check:null,L.T("Décroissant","Descending"),null,()=>{SortBy(sortKey,-1);return Task.FromResult(0);}));return m;}
  ContextMenu ViewMenu(){var m=new ContextMenu();
   m.Items.Add(Item(Icons.View,L.T("Détails","Details"),null,()=>{SetTiles(false);return Task.FromResult(0);},true,!tiles));m.Items.Add(Item(Icons.Tiles,L.T("Vignettes","Tiles"),null,()=>{SetTiles(true);return Task.FromResult(0);},true,tiles));
   m.Items.Add(new Separator());m.Items.Add(Item(treeShown?Icons.Check:null,L.T("Volet de navigation","Navigation pane"),null,()=>{treeShown=!treeShown;ApplyPanes();return Task.FromResult(0);}));
   m.Items.Add(Item(detailsShown?Icons.Check:null,L.T("Volet Détails","Details pane"),null,()=>{detailsShown=!detailsShown;ApplyPanes();return Task.FromResult(0);}));return m;}
  ContextMenu MoreMenu(){var m=new ContextMenu();var sel=Selected();bool single=sel.Count==1;
   m.Items.Add(Item(Icons.SelectAll,L.T("Tout sélectionner","Select all"),"Ctrl+A",()=>{SelectAll();return Task.FromResult(0);}));
   m.Items.Add(Item(Icons.Link,L.T("Copier le chemin","Copy path"),null,()=>Main.Call("copyPath",new Dictionary<string,object>{{"path","/"+(single?sel[0].Path:current)}})));
   m.Items.Add(Item(Icons.Details,L.T("Propriétés","Properties"),null,()=>{Properties(sel.Count>0?sel:null);return Task.FromResult(0);},sel.Count>0));
   m.Items.Add(new Separator());m.Items.Add(Item(Icons.Refresh,L.T("Actualiser","Refresh"),"F5",async()=>{cache.Clear();await Navigate(current,"keep",false);}));return m;}
  ContextMenu Menu(List<FxEntry> items){
   var m=new ContextMenu();bool sel=items.Count>0,single=items.Count==1,b=Busy();
   Action<string,string,string,Func<Task>,bool> add=(glyph,label,key,fn,enabled)=>m.Items.Add(Item(glyph,label,key,fn,enabled&&!b));
   if(sel){
    add(Icons.Open,L.T("Ouvrir","Open"),L.T("Entrée","Enter"),()=>Open(items[0]),single);
    add(Icons.Cut,L.T("Couper","Cut"),"Ctrl+X",()=>{Copy(true,items);return Task.FromResult(0);},true);add(Icons.Copy,L.T("Copier","Copy"),"Ctrl+C",()=>{Copy(false,items);return Task.FromResult(0);},true);
    add(Icons.Rename,L.T("Renommer","Rename"),"F2",()=>Rename(items),single);add(Icons.Delete,L.T("Supprimer","Delete"),L.T("Suppr","Del"),()=>Remove(items),true);
    if(single&&items[0].IsFile)add(Icons.Download,L.T("Télécharger","Download"),"",()=>Main.Call("download",new Dictionary<string,object>{{"path",items[0].Path}}),true);
    m.Items.Add(new Separator());add(Icons.Link,L.T("Copier le chemin","Copy path"),"",()=>Main.Call("copyPath",new Dictionary<string,object>{{"path","/"+items[0].Path}}),single);
    add(Icons.Details,L.T("Propriétés","Properties"),"",()=>{Properties(items);return Task.FromResult(0);},true);
   }else{
    var view=new MenuItem{Header=L.T("Affichage","View"),Icon=Icons.Glyph(Icons.View,13)};view.Items.Add(Item(Icons.View,L.T("Détails","Details"),null,()=>{SetTiles(false);return Task.FromResult(0);}));view.Items.Add(Item(Icons.Tiles,L.T("Vignettes","Tiles"),null,()=>{SetTiles(true);return Task.FromResult(0);}));m.Items.Add(view);
    var sort=new MenuItem{Header=L.T("Trier par","Sort by"),Icon=Icons.Glyph(Icons.Sort,13)};foreach(var k in new[]{new[]{"name",L.T("Nom","Name")},new[]{"type","Type"},new[]{"size",L.T("Taille","Size")}}){string key=k[0];sort.Items.Add(Item(sortKey==key?Icons.Check:null,k[1],null,()=>{SortBy(key,sortDir);return Task.FromResult(0);}));}m.Items.Add(sort);
    add(Icons.Refresh,L.T("Actualiser","Refresh"),"F5",async()=>{cache.Clear();await Navigate(current,"keep",false);},true);m.Items.Add(new Separator());
    add(Icons.Paste,L.T("Coller","Paste"),"Ctrl+V",()=>Paste(current,clipboard),clipboard!=null&&clipboard.Bot==bot);
    var nw=new MenuItem{Header=L.T("Nouveau","New"),Icon=Icons.Glyph(Icons.Add,13),IsEnabled=!b};nw.Items.Add(Item(null,L.T("Dossier","Folder"),null,NewFolder));nw.Items.Add(Item(null,L.T("Fichier texte","Text file"),null,NewFile));m.Items.Add(nw);
    add(Icons.Upload,L.T("Importer depuis ce PC…","Import from this PC…"),"",Import,true);
   }
   return m;
  }

  // ---------- Opérations ----------
  List<FxEntry> ChosenOr(List<FxEntry> items){var r=items??Selected();if(r.Count==0)throw new Exception(L.T("Sélectionnez au moins un élément.","Select at least one item."));return r;}
  void Copy(bool cut,List<FxEntry> items){var r=ChosenOr(items);clipboard=new Clip{Bot=bot,Cut=cut,Paths=r.Select(x=>x.Path).ToList()};RefreshView();Main.ShowNotice(r.Count+L.T(" élément"+(r.Count>1?"s":"")+" prêt"+(r.Count>1?"s":"")+" à "," item"+(r.Count>1?"s":"")+" ready to ")+(cut?L.T("déplacer.","move."):L.T("copier.","copy.")));}
  async Task Operation(string op,Dictionary<string,object> data){
   if(!Active())throw new Exception(L.T("Connectez PufferPanel.","Connect to the server agent."));if(Busy())throw new Exception(L.T("Une opération est déjà en cours.","An operation is already running."));
   localBusy=true;Toolbar();
   try{data["operation"]=op;data["bot"]=bot;data["confirmed"]=true;await Main.Call("fileOp",data);cache.Clear();await Navigate(current,"keep",true);Main.ShowNotice(L.T("Opération terminée.","Operation finished."));}
   finally{localBusy=false;Toolbar();}
  }
  async Task Paste(string destination,Clip clip){
   if(clip==null||clip.Bot!=bot)throw new Exception(L.T("Aucun élément à coller pour ce bot.","Nothing to paste for this bot."));var captured=new Clip{Bot=clip.Bot,Cut=clip.Cut,Paths=clip.Paths.ToList()};
   if(captured.Cut&&!Dialogs.Confirm(Main,L.T("Déplacer les éléments ?","Move the items?"),L.T("Déplacer ","Move ")+captured.Paths.Count+L.T(" élément(s) vers /"," item(s) to /")+destination+L.T(" ? La copie sera vérifiée avant suppression des originaux.","? The copy is verified before the originals are deleted.")))return;
   await Operation(captured.Cut?"move":"copy",new Dictionary<string,object>{{"paths",captured.Paths.ToArray()},{"destination",destination}});if(captured.Cut&&clipboard==clip)clipboard=null;RefreshView();
  }
  async Task Rename(List<FxEntry> items){var r=ChosenOr(items);if(r.Count!=1)throw new Exception(L.T("Sélectionnez un seul élément.","Select a single item."));var item=r[0];
   string name=AskWithValue(L.T("Renommer","Rename"),L.T("Nouveau nom pour ","New name for ")+item.Name,item.Name);if(string.IsNullOrEmpty(name)||name==item.Name)return;
   await Operation("rename",new Dictionary<string,object>{{"paths",new[]{item.Path}},{"name",name}});}
  string AskWithValue(string title,string text,string initial){
   // Saisie pré-remplie : le nom est sélectionné sans l'extension, comme dans Windows.
   string value=null;var input=Ui.Input(initial);var w=new Window{Owner=Main,Title=title,Width=440,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Background=Ui.B("Panel"),FontFamily=Ui.Sans};
   var ok=new Button{Content=L.T("Confirmer","Confirm"),Style=Ui.S("DkPrimary"),IsDefault=true};var cancel=new Button{Content=L.T("Annuler","Cancel"),Style=Ui.S("DkButton"),IsCancel=true,Margin=new Thickness(0,0,8,0)};ok.Click+=(s,e)=>{value=input.Text.Trim();w.DialogResult=true;};
   var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};row.Children.Add(cancel);row.Children.Add(ok);
   w.Content=new Border{Padding=new Thickness(24,22,24,20),Child=Ui.Stack(10,Ui.T(title,17,"Text",true),Ui.T(text,13,"Secondary"),input,row)};
   w.Loaded+=(s,e)=>{input.Focus();int dot=initial.LastIndexOf('.');input.Select(0,dot>0?dot:initial.Length);};
   return w.ShowDialog()==true?value:null;
  }
  async Task Remove(List<FxEntry> items){var r=ChosenOr(items);string text=r.Count==1?r[0].Name:r.Count+L.T(" éléments"," items");
   if(!Dialogs.Confirm(Main,L.T("Supprimer définitivement ?","Delete permanently?"),L.T("Supprimer ","Delete ")+text+L.T(" ? Le contenu des dossiers sélectionnés sera également supprimé.","? The content of the selected folders is deleted too.")))return;
   await Operation("delete",new Dictionary<string,object>{{"paths",r.Select(x=>x.Path).ToArray()}});}
  async Task NewFolder(){string name=Dialogs.Ask(Main,L.T("Nouveau dossier","New folder"),L.T("Nom du dossier à créer","Name of the folder to create"),L.T("Nom du dossier","Folder name"));if(!string.IsNullOrEmpty(name))await Operation("mkdir",new Dictionary<string,object>{{"destination",current},{"name",name}});}
  async Task NewFile(){string name=Dialogs.Ask(Main,L.T("Nouveau fichier","New file"),"Exemple : app.py ou requirements.txt",L.T("Nom du fichier","File name"));if(string.IsNullOrEmpty(name))return;if(name.IndexOfAny(new[]{'/','\\'})>=0||name=="."||name=="..")throw new Exception(L.T("Indiquez un nom sans dossier.","Enter a name without a folder."));await owner.OpenEditor(Join(current,name),true);cache.Clear();await Navigate(current,"keep",false);}
  async Task Download(){var r=ChosenOr(null);if(r.Count!=1||!r[0].IsFile)throw new Exception(L.T("Sélectionnez un fichier.","Select a file."));await Main.Call("download",new Dictionary<string,object>{{"path",r[0].Path}});}
  async Task Import(){var plan=await Main.Call("import",new Dictionary<string,object>{{"folder",current}});if(plan!=null)await ImportDialog.Show(owner,plan);cache.Clear();await Navigate(current,"keep",false);}
  void Properties(List<FxEntry> items){var r=ChosenOr(items);var files=r.Where(x=>x.IsFile).ToList();
   Dialogs.Confirm(Main,L.T("Propriétés","Properties"),r.Count==1?r[0].Name+" · "+r[0].Type+" · "+(r[0].IsFile?SizeText(r[0].Size)+" · ":"")+"/"+r[0].Path:r.Count+L.T(" éléments · "," items · ")+files.Count+L.T(" fichier(s) · "," file(s) · ")+SizeText(files.Sum(x=>x.Size)));}
  void SelectAll(){if(tiles)tileList.SelectAll();else list.SelectAll();}

  // ---------- Glisser-déposer interne (déplacement ; Ctrl = copie) ----------
  void DragOver(DragEventArgs e,string destination){
   e.Effects=DragDropEffects.None;if(destination==null||Busy()||!e.Data.GetDataPresent("application/x-disdock-files")){e.Handled=true;return;}
   e.Effects=(e.KeyStates&DragDropKeyStates.ControlKey)!=0?DragDropEffects.Copy:DragDropEffects.Move;e.Handled=true;
  }
  void Drop(DragEventArgs e,string destination){
   if(destination==null||!e.Data.GetDataPresent("application/x-disdock-files"))return;e.Handled=true;
   var data=Json.Decode((string)e.Data.GetData("application/x-disdock-files"));bool copy=(e.KeyStates&DragDropKeyStates.ControlKey)!=0;
   Ui.Run(async()=>{if(Json.Str(data,"bot")!=bot)throw new Exception(L.T("Déplacement disponible uniquement dans le même bot.","Moving is only available within the same bot."));await Paste(destination,new Clip{Bot=bot,Cut=!copy,Paths=Json.Array(Json.Get(data,"paths")).Select(x=>Convert.ToString(x)).ToList()});});
  }

  // ---------- Raccourcis clavier ----------
  void KeyDown(object sender,KeyEventArgs e){
   var mods=Keyboard.Modifiers;Key key=e.Key==Key.System?e.SystemKey:e.Key;
   if((mods==ModifierKeys.Alt&&key==Key.D)||(mods==ModifierKeys.Control&&key==Key.L)){e.Handled=true;EditAddress();return;}
   if(mods==ModifierKeys.Control&&key==Key.E){e.Handled=true;search.Focus();return;}
   if(Keyboard.FocusedElement is TextBox)return;
   if(mods==ModifierKeys.Control&&(key==Key.A||key==Key.C||key==Key.X||key==Key.V)){e.Handled=true;Ui.Run(()=>{if(key==Key.A)SelectAll();else if(key==Key.C)Copy(false,null);else if(key==Key.X)Copy(true,null);else return Paste(current,clipboard);return Task.FromResult(0);});return;}
   if(key==Key.F2){e.Handled=true;Ui.Run(()=>Rename(null));}
   else if(key==Key.Delete){e.Handled=true;Ui.Run(()=>Remove(null));}
   else if(key==Key.Enter){var r=Selected();if(r.Count==1){e.Handled=true;Ui.Run(()=>Open(r[0]));}}
   else if(key==Key.Back){e.Handled=true;Ui.Run(()=>Navigate(Parent(current),"push",false));}
   else if(key==Key.F5){e.Handled=true;Ui.Run(async()=>{cache.Clear();await Navigate(current,"keep",false);});}
   else if(mods==ModifierKeys.Alt&&key==Key.Left){e.Handled=true;Ui.Run(Back);}
   else if(mods==ModifierKeys.Alt&&key==Key.Right){e.Handled=true;Ui.Run(Forward);}
  }

  // Auto-test : alimente l'explorateur avec des entrées locales (aucun appel réseau).
  internal void Fixture(IEnumerable<FxEntry> items){entries=items.ToList();current="";cache[""]=entries;Loaded=true;RefreshView();Crumbs();RenderTree();}
  internal int VisibleCount{get{return visible.Count;}}
  internal void SetSearch(string text){search.Text=text;}
  internal void SelectFirst(int n){list.SelectedItems.Clear();foreach(var x in visible.Take(n))list.SelectedItems.Add(x);}
 }

 // Import : un choix par fichier (importer, ignorer, garder les deux, remplacer).
 static class ImportDialog {
  public static Task Show(BotsView owner,object plan){
   var w=new Window{Owner=owner.Main,Title=L.T("Importer des fichiers","Import files"),Width=620,SizeToContent=SizeToContent.Height,MaxHeight=700,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=Ui.B("Panel"),FontFamily=Ui.Sans,ResizeMode=ResizeMode.NoResize};
   var rows=new StackPanel();var selects=new List<KeyValuePair<string,ComboBox>>();
   Button apply=new Button{Content=L.T("Importer","Import"),Style=Ui.S("DkPrimary")};Button cancel=new Button{Content=L.T("Annuler","Cancel"),Style=Ui.S("DkButton"),Margin=new Thickness(0,0,8,0)};
   Action count=()=>apply.Content=L.T("Importer ","Import ")+selects.Count(x=>St.Value(x.Value)!="skip")+L.T(" fichier(s)"," file(s)");
   foreach(var item in Json.Array(Json.Get(plan,"items"))){
    bool exists=Json.Bool(item,"exists");string name=Json.Str(item,"name");
    var combo=exists?St.Combo(new[]{"skip",L.T("Ignorer","Skip")},new[]{"keepBoth",L.T("Garder les deux","Keep both")}):St.Combo(new[]{"import",L.T("Importer","Import")},new[]{"skip",L.T("Ignorer","Skip")});
    if(exists&&Json.Bool(item,"canReplace"))combo.Items.Add(new ComboBoxItem{Content=L.T("Remplacer","Replace"),Tag="replace"});
    combo.SelectionChanged+=(s,e)=>count();selects.Add(new KeyValuePair<string,ComboBox>(name,combo));
    var icon=Icons.Item(name,!Json.Bool(item,"isDirectory"),28);icon.Margin=new Thickness(0,0,10,0);
    var label=Ui.Stack(2,Ui.T(name,13,"Text",true),Ui.Small(exists?(Json.Bool(item,"isDirectory")?L.T("Un dossier porte déjà ce nom","A folder already has this name"):L.T("Fichier déjà présent dans ce dossier","File already in this folder")):L.T("Nouveau fichier","New file")));
    var row=new DockPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(icon,Dock.Left);row.Children.Add(icon);DockPanel.SetDock(combo,Dock.Right);combo.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(combo);row.Children.Add(label);rows.Children.Add(row);
   }
   count();bool working=false,applied=false;
   apply.Click+=async(s,e)=>await Ui.Run(async()=>{
    if(working)return;if(Json.Str(owner.Main.S,"selected")!=Json.Str(plan,"botId"))throw new Exception(L.T("Le bot sélectionné a changé. Relancez l’import.","The selected bot changed. Start the import again."));
    working=true;apply.IsEnabled=cancel.IsEnabled=false;
    try{var choices=selects.Select(x=>(object)new Dictionary<string,object>{{"name",x.Key},{"mode",St.Value(x.Value)}}).ToArray();
     var r=await owner.Main.Call("importApply",new Dictionary<string,object>{{"ticket",Json.Str(plan,"ticket")},{"bot",Json.Str(plan,"botId")},{"choices",choices}});
     applied=true;w.Close();owner.Main.ShowNotice(Json.Str(r,"imported")+L.T(" fichier(s) importé(s), "," file(s) imported, ")+Json.Str(r,"skipped")+L.T(" ignoré(s), "," skipped, ")+Json.Str(r,"renamed")+L.T(" renommé(s)."," renamed."));}
    finally{working=false;apply.IsEnabled=cancel.IsEnabled=true;}
   });
   cancel.Click+=(s,e)=>w.Close();
   w.Closing+=(s,e)=>{if(working){e.Cancel=true;return;}if(!applied)Ui.Run(()=>owner.Main.Call("importCancel"));};
   var foot=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};foot.Children.Add(cancel);foot.Children.Add(apply);
   w.Content=new Border{Padding=new Thickness(24,22,24,20),Child=Ui.Stack(8,Ui.T(L.T("Importer des fichiers","Import files"),17,"Text",true),Ui.T(L.T("Destination : ","Destination: ")+Json.Str(plan,"botName")+" · "+Json.Str(plan,"folder"),13,"Secondary"),new ScrollViewer{Content=rows,MaxHeight=420,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Ui.Small(L.T("Seuls les fichiers du bot et du dossier indiqués sont concernés. Les remplacements sont sauvegardés localement et chiffrés.","Only the files of the given bot and folder are affected. Replaced files are backed up locally and encrypted.")),foot)};
   w.ShowDialog();return Task.FromResult(0);
  }
 }
}
