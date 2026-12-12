// Disdock website: language switch, screenshot gallery, latest version number.
(function(){
 var root=document.documentElement;
 function setLang(l){root.setAttribute("data-lang",l);root.lang=l;try{localStorage.setItem("disdock-lang",l);}catch(e){}}
 document.querySelectorAll("[data-set-lang]").forEach(function(b){b.addEventListener("click",function(){setLang(b.getAttribute("data-set-lang"));});});

 var tabs=document.querySelectorAll("[data-shot]");
 tabs.forEach(function(t){t.addEventListener("click",function(){
  var name=t.getAttribute("data-shot");
  tabs.forEach(function(o){o.setAttribute("aria-selected",o===t?"true":"false");});
  document.getElementById("shot-en").src="assets/en/"+name+".png";
  document.getElementById("shot-fr").src="assets/fr/"+name+".png";
  // Window title: the tab label in the current language.
  var label=t.querySelector("[lang='"+root.getAttribute("data-lang")+"']");
  document.getElementById("shot-title").textContent="Disdock — "+(label?label.textContent:"");
 });});

 // Latest release, to show its number next to the download button (the link itself always works).
 fetch("https://api.github.com/repos/fpvs60/disdock/releases/latest",{headers:{Accept:"application/vnd.github+json"}})
  .then(function(r){return r.ok?r.json():null;})
  .then(function(rel){
   if(!rel||!/^v\d+\.\d+\.\d+$/.test(rel.tag_name||""))return;
   var v=rel.tag_name.slice(1);
   document.querySelectorAll("#version [lang]").forEach(function(s){
    s.textContent=(s.lang==="fr"?"Version "+v+" · Windows 10/11 · licence MIT":"Version "+v+" · Windows 10/11 · MIT license");
   });
  }).catch(function(){});
})();
