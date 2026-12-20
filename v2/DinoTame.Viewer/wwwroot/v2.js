'use strict'
const $=s=>document.querySelector(s), picked=new Set()
let rows=[],sort='level',dir=-1
const columns={species:'Dino',level:'Level',tameLevel:'Zähmung',earnedLevels:'Bonus',xp:'XP',hpPercent:'Leben',deadMinutes:'Wiederbelebung',id:'ID'}
const health=r=>r.hpPercent<=0?3:r.hpPercent<100?2:1
function loadPlayer(data){
 if(!data.player?.displayName||!Array.isArray(data.dinos))throw Error()
 const list=data.dinos.map(d=>{
  const id=String(d.id).replaceAll('-','').toLowerCase()
  if(!/^[a-f0-9]{8,32}$/.test(id)||typeof d.species!=='string'||!Number.isFinite(d.hpPercent)||d.hpPercent<0||d.hpPercent>100)throw Error()
  return {...d,id}
 })
 if(new Set(list.map(r=>r.id)).size!==list.length)throw Error()
 for(const r of list){
  let n=8
  while(n<r.id.length&&list.some(x=>x!==r&&x.id.startsWith(r.id.slice(0,n))))n++
  r.short=r.id.slice(0,n)
 }
 const ids=new Set([...picked].map(r=>r.id))
 rows=list;picked.clear()
 for(const r of rows)if(ids.has(r.id))picked.add(r)
 const p=data.player
 $('#owner').textContent=p.displayName+' · '+p.eggPaste+' Eierpaste · '+p.meat+' Fleisch'
 const action=$('#action'),previous=action.value
 action.replaceChildren()
 for(const [key,label] of Object.entries({details:'Details',arena:'Arena',feed:'Füttern',favorite:'Favorit hinzufügen',unfavorite:'Favorit entfernen',release:'Freilassen'})){
  if(commands[key]&&(key!=='release'||commands.confirm))action.add(new Option(label+' · '+commands[key],key))
 }
 if([...action.options].some(o=>o.value===previous))action.value=previous
 render()
}
function command(){
 const a=$('#action').value,selected=[...picked],many=a==='release'
 let msg='',cmd=''
 if(!a)msg='Keine Befehle verfügbar.'
 else if(!selected.length)msg='Wähle einen Dino aus.'
 else if(selected.length>(many?5:1))msg=many?'Höchstens fünf Dinos auswählen.':'Für diesen Befehl genau einen Dino auswählen.'
 else if(['arena','feed'].includes(a)&&health(selected[0])===3)msg='Wähle einen lebenden Dino.'
 else {
  cmd=commands[a]+' '+selected.map(r=>r.short).join(' ')+(a==='feed'?' 1':'')
  if(many)msg='Freilassen ist endgültig. Erst '+commands.confirm+' im Chat bestätigt die Aktion.'
 }
 $('#cmd').value=cmd;$('#copy').disabled=!cmd;$('#note').textContent=msg
}
function render(){
 const q=$('#query').value.trim().toLowerCase(),f=$('#health').selectedIndex
 const list=rows.filter(r=>(!$('#fav').checked||r.favorite)&&(!f||health(r)===f)&&[r.species,r.id,r.nickname,r.name].join(' ').toLowerCase().includes(q))
 list.sort((a,b)=>dir*(typeof a[sort]==='number'?a[sort]-b[sort]:String(a[sort]).localeCompare(String(b[sort]),'de',{numeric:true})))
 for(const r of picked)if(!list.includes(r))picked.delete(r)
 $('tbody').replaceChildren()
 for(const r of list){
  const tr=$('tbody').insertRow(),td=tr.insertCell(),c=document.createElement('input'),img=new Image()
  c.type='checkbox';c.checked=picked.has(r);c.setAttribute('aria-label',r.species+' '+r.short)
  c.onchange=()=>{if(c.checked)picked.add(r);else picked.delete(r);summary()}
  img.alt='';img.onerror=()=>{img.onerror=null;img.src='design/Dinospur.svg'}
  const icon=iconNames.get(r.species.replaceAll('_',' ').toLowerCase())
  img.src=icon?'dino_icons/'+encodeURIComponent(icon)+'.png':'design/Dinospur.svg'
  td.append(c,img,(r.nickname?r.nickname+' · '+r.species:r.species)+(r.favorite?' ★':''))
  for(const key of Object.keys(columns).slice(1)){
   const cell=tr.insertCell()
   if(key==='hpPercent'){cell.textContent=health(r)===3?'Tot':Number(r.hpPercent.toFixed(1))+' %';cell.style.color=['','#35edff','#ffd280','#ff81ad'][health(r)]}
   else if(key==='deadMinutes')cell.textContent=health(r)===3?r.deadMinutes+' min':'–'
   else if(key==='id'){cell.textContent=r.short;cell.title=r.id}
   else cell.textContent=r[key]??'–'
  }
 }
 function summary(){$('#status').textContent=!rows.length?'Deine Sammlung ist noch leer.':list.length+' von '+rows.length+' Dinos · '+picked.size+' ausgewählt';command()}
 summary()
 document.querySelectorAll('th').forEach(t=>t.setAttribute('aria-sort',t.dataset.key===sort?(dir>0?'ascending':'descending'):'none'))
}
for(const [key,title] of Object.entries(columns)){
 const th=document.createElement('th'),b=document.createElement('button')
 th.dataset.key=key;b.textContent=title;b.onclick=()=>{dir=sort===key?-dir:1;sort=key;render()}
 th.append(b);$('thead tr').append(th)
}
$('#action').onchange=command;$('#clear').onclick=()=>{picked.clear();render()}
$('#query').oninput=$('#health').onchange=$('#fav').onchange=render
$('#copy').onclick=async()=>{try{await navigator.clipboard.writeText($('#cmd').value);$('#note').textContent+=' Kopiert. Im Chat einfügen.'}catch{$('#cmd').select();$('#note').textContent+=' Text manuell kopieren.'}}

let commands={},session='',timer,expiry,busy=false,retry=15000,last='',version=0
const channel=new BroadcastChannel('dinotame')
function clearPlayer(){
 clearTimeout(expiry)
 session='';last='';rows=[];commands={};picked.clear()
 $('#owner').textContent='Sammlung v2'
 $('#collection').hidden=$('#logout').hidden=true
 $('#query').value='';$('#fav').checked=false;$('#health').selectedIndex=0
 $('#action').replaceChildren()
 $('#sync').textContent=''
 render()
}
function signedOut(){
 version++;clearTimeout(timer);clearPlayer()
 $('#refresh').hidden=true
 $('#login').hidden=false
 if(location.search==='?error=login')$('#sync').textContent='Anmeldung abgebrochen oder fehlgeschlagen.'
}
async function refresh(){
 if(busy||document.hidden)return
 busy=true
 clearTimeout(timer)
 const start=version
 let delay=30000
 try{
  const response=await fetch('/api/me',{cache:'no-store',signal:AbortSignal.timeout(10000)})
  if(version!==start)return
  if(response.status===401){signedOut();return}
  const current=response.headers.get('X-Session')
  if(current!==session)clearPlayer()
  if(!response.ok||!current)throw Error()
  const data=await response.json()
  if(version!==start)return
  if(!data.player&&rows.length)clearPlayer()
  $('#owner').hidden=false
  if(session!==current)channel.postMessage(current)
  session=current
  clearTimeout(expiry)
  expiry=setTimeout(signedOut,Number(response.headers.get('X-Expires'))-Date.now())
  $('#login').hidden=true
  $('#refresh').hidden=$('#logout').hidden=false
  commands=data.commands
  $('#collection').hidden=!data.player
  if(data.player)loadPlayer(data)
  last='Stand '+new Date().toLocaleTimeString('de-DE')
  $('#sync').textContent=last+(data.player?'':' · Noch kein Profil.'+(commands.register?' Sende '+commands.register+' im Chat.':''))
  retry=15000
 }catch{
  if(version!==start)return
  $('#refresh').hidden=false
  $('#sync').textContent='Server vorübergehend nicht erreichbar. '+last
  delay=retry=Math.min(240000,retry*2)
 }finally{
  busy=false
  if(version===start&&!document.hidden)timer=setTimeout(refresh,delay)
  else if(version!==start&&$('#login').hidden&&!document.hidden)refresh()
 }
}
channel.onmessage=({data})=>{
 if(!data)signedOut()
 else if(data!==session){version++;clearPlayer();refresh()}
}
$('#logout').onclick=async()=>{
 signedOut()
 try{
  const res=await fetch('/auth/logout',{method:'POST',headers:{'X-Logout':'1'}})
  if(!res.ok)throw Error()
  channel.postMessage(null)
 }catch{
  $('#sync').textContent='Abmeldung fehlgeschlagen. Bitte erneut abmelden.'
  $('#logout').hidden=false
 }
}
$('#refresh').onclick=refresh
document.addEventListener('visibilitychange',()=>{
 if(document.hidden){clearTimeout(timer);$('#collection').hidden=true;$('#owner').hidden=true;version++}
 else refresh()
})
window.onpagehide=()=>{version++;clearPlayer()}
window.onpageshow=refresh
