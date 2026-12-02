using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DockApp {
 public sealed class ExplorerItem {
  public string Name,Path;public bool IsFile;public double Size;
 }
 public sealed class ExplorerPlanEntry {
  public string Source,Destination;public bool IsFile;public double Size;
 }
 public sealed class FileExplorer {
  readonly Api api;readonly string id;readonly Action check;readonly Action<int,int,string> progress;
  const int MaxEntries=1000;const long MaxFile=20L*1024*1024,MaxTotal=100L*1024*1024;
  public FileExplorer(Api api,string id,Action check,Action<int,int,string> progress=null){this.api=api;this.id=id;this.check=check;this.progress=progress;}
  public static string Normalize(string value,bool allowRoot=true){value=(value??"").Replace('\\','/').Trim('/');Api.FilePath(value);if(value.Any(c=>char.IsControl(c)))throw new Exception(L.T("Chemin contenant un caractère de contrôle.","Path contains a control character."));if(!allowRoot&&value=="")throw new Exception(L.T("L’opération sur la racine du bot est interdite.","Operations on the bot root folder are not allowed."));return value;}
  public static string Name(string value){if(string.IsNullOrWhiteSpace(value)||value=="."||value==".."||value.IndexOfAny(new[]{'/','\\',':','\0'})>=0||value.Any(c=>char.IsControl(c)))throw new Exception(L.T("Nom invalide. Indiquez un nom sans dossier.","Invalid name. Enter a name without a folder."));return value;}
  public static string Parent(string path){int index=path.LastIndexOf('/');return index<0?"":path.Substring(0,index);}
  public static string Leaf(string path){int index=path.LastIndexOf('/');return index<0?path:path.Substring(index+1);}
  public static string Join(string parent,string name){return parent==""?name:parent+"/"+name;}
  public static bool Within(string candidate,string parent){return candidate==parent||candidate.StartsWith(parent+"/",StringComparison.Ordinal);}
  public static List<string> Roots(IEnumerable<string> paths){var result=paths.Select(p=>Normalize(p,false)).Distinct(StringComparer.Ordinal).OrderBy(p=>p.Length).ThenBy(p=>p,StringComparer.Ordinal).ToList();if(result.Count==0||result.Count>MaxEntries)throw new Exception(L.T("Sélection vide ou trop volumineuse.","Empty or too large selection."));return result.Where(p=>!result.Any(other=>other!=p&&Within(p,other))).ToList();}
  string Route(string path){return Api.Root(id)+"/file/"+Api.FilePath(path);}
  public async Task<List<ExplorerItem>> List(string path){check();path=Normalize(path);var data=await api.Get(Route(path));check();object entries=data is object[]?data:Json.Get(data,"files");if(entries==null)throw new Exception(L.T("Le chemin demandé n’est pas un dossier.","The requested path is not a folder."));return Json.Array(entries).Select(x=>{string name=Name(Json.Str(x,"name"));return new ExplorerItem{Name=name,Path=Join(path,name),IsFile=Json.Bool(x,"isFile"),Size=Json.Num(x,"size")};}).OrderBy(x=>x.IsFile).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();}
  async Task<ExplorerItem> Find(string path){var list=await List(Parent(path));var item=list.FirstOrDefault(x=>x.Path==path);if(item==null)throw new Exception(L.T("Élément introuvable : ","Item not found: ")+path);return item;}
  public async Task MakeDirectory(string path){path=Normalize(path,false);var existing=await List(Parent(path));if(existing.Any(x=>x.Path==path))throw new Exception(L.T("Un élément porte déjà ce nom.","An item already has this name."));check();await api.Request("PUT",Route(path)+"?folder=true",new byte[0],"application/octet-stream");check();}
  public async Task Delete(IEnumerable<string> sourcePaths){var paths=Roots(sourcePaths);foreach(string path in paths)await Find(path);int done=0;foreach(string path in paths){check();await api.Request("DELETE",Route(path));check();if(progress!=null)progress(++done,paths.Count,path);}}
  async Task Walk(ExplorerItem source,string destination,int depth,List<ExplorerPlanEntry> plan){if(depth>16||plan.Count>=MaxEntries)throw new Exception(L.T("Opération limitée à 1 000 éléments et 16 niveaux de dossiers.","Operation limited to 1,000 items and 16 folder levels."));plan.Add(new ExplorerPlanEntry{Source=source.Path,Destination=destination,IsFile=source.IsFile,Size=source.Size});if(source.IsFile){if(source.Size>MaxFile)throw new Exception(L.T("Copie limitée à 20 Mo par fichier.","Copy limited to 20 MB per file."));}else foreach(var child in await List(source.Path))await Walk(child,Join(destination,child.Name),depth+1,plan);}
  public async Task Transfer(IEnumerable<string> sourcePaths,string destination,bool move,string rename=null){
   var paths=Roots(sourcePaths);destination=Normalize(destination);if(rename!=null){Name(rename);if(paths.Count!=1)throw new Exception(L.T("Sélectionnez un seul élément à renommer.","Select a single item to rename."));}
   var existing=await List(destination);var occupied=new HashSet<string>(existing.Select(x=>x.Name),StringComparer.Ordinal);var plan=new List<ExplorerPlanEntry>();
   foreach(string path in paths){var source=await Find(path);if(!source.IsFile&&Within(destination,path))throw new Exception(L.T("Un dossier ne peut pas être copié dans lui-même.","A folder cannot be copied into itself."));string targetName=rename??source.Name;
    if(occupied.Contains(targetName)){if(!move&&rename==null&&Parent(path)==destination){string stem=source.Name,extension="";int dot=source.IsFile?stem.LastIndexOf('.'):-1;if(dot>0){extension=stem.Substring(dot);stem=stem.Substring(0,dot);}int copy=1;do{targetName=stem+L.T(" - Copie"," - Copy")+(copy==1?"":" ("+copy+")")+extension;copy++;}while(occupied.Contains(targetName));}else throw new Exception(L.T("Destination existante : ","Existing destination: ")+targetName+L.T(". Aucun élément n’a été remplacé.",". No item was replaced."));}
    occupied.Add(targetName);await Walk(source,Join(destination,targetName),0,plan);
   }
   if(plan.Where(x=>x.IsFile).Sum(x=>x.Size)>MaxTotal)throw new Exception(L.T("Opération limitée à 100 Mo au total.","Operation limited to 100 MB in total."));
   int done=0;long totalBytes=0;var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
   foreach(var item in plan){check();if(item.IsFile){byte[] bytes=await api.Request("GET",Route(item.Source));totalBytes+=bytes.LongLength;if(bytes.LongLength>MaxFile||totalBytes>MaxTotal)throw new Exception(L.T("Copie limitée à 20 Mo par fichier et 100 Mo au total. Les originaux sont conservés.","Copy limited to 20 MB per file and 100 MB in total. The originals are kept."));string hash=TextSafety.Hash(bytes);await api.PutFile(id,item.Destination,bytes);byte[] uploaded=await api.Request("GET",Route(item.Destination));if(TextSafety.Hash(uploaded)!=hash)throw new Exception(L.T("La copie n’a pas pu être vérifiée. Les sources sont conservées.","The copy could not be verified. The sources are kept."));hashes[item.Source]=hash;}else await api.Request("PUT",Route(item.Destination)+"?folder=true",new byte[0],"application/octet-stream");check();if(progress!=null)progress(++done,plan.Count,item.Destination);}
   if(move){
    // Re-check the complete source inventory before deleting anything.
    var current=new List<ExplorerPlanEntry>();foreach(string path in paths)await Walk(await Find(path),path,0,current);
    var expected=plan.Select(x=>x.Source+"|"+x.IsFile).OrderBy(x=>x,StringComparer.Ordinal);var actual=current.Select(x=>x.Source+"|"+x.IsFile).OrderBy(x=>x,StringComparer.Ordinal);
    if(!expected.SequenceEqual(actual))throw new Exception(L.T("La source a changé pendant la copie. Les copies et les originaux sont conservés.","The source changed during the copy. The copies and the originals are kept."));
    foreach(var item in plan.Where(x=>x.IsFile)){check();if(TextSafety.Hash(await api.Request("GET",Route(item.Source)))!=hashes[item.Source])throw new Exception(L.T("Un fichier source a changé. Les copies et les originaux sont conservés.","A source file changed. The copies and the originals are kept."));}
    foreach(string path in paths){check();try{await api.Request("DELETE",Route(path));}catch{throw new Exception(L.T("La copie est vérifiée, mais la suppression d’un original a échoué. Vérifiez les deux emplacements avant de relancer.","The copy is verified, but deleting an original failed. Check both locations before trying again."));}}
   }
  }
 }
}
