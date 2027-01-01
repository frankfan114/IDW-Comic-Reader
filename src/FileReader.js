// File selection stays local. Only an explicit cache request writes comic pages.
const fileCrcTable=Uint32Array.from({length:256},(_,n)=>{
 for(let j=0;j<8;j++) n=(n>>>1)^((n&1)?0xedb88320:0);
 return n>>>0;
});
function checkCrc(data,expected) {
 let value=0xffffffff;
 for(let i=0;i<data.length;i++) value=fileCrcTable[(value^data[i])&255]^(value>>>8);
 if (((~value)>>>0)!==expected) throw new Error('校验未通过，请确认 ZIP 已下载完整。');
}
async function loadArchive(file) {
 const bad='请选择阅读器生成的 IDW-Library.zip 原文件，无需解压。';
 if (!file || !Number.isSafeInteger(file.size) || file.size<100) throw new Error(bad);
 const tail=new DataView(await file.slice(file.size-62).arrayBuffer());
 if(tail.byteLength!==62 || tail.getUint32(0,true)!==0x06054b50 || tail.getUint16(20,true)!==40)
  throw new Error(bad);
 const tag=new TextDecoder().decode(new Uint8Array(tail.buffer,22,40));
 if(!/^IDWREAD1[0-9A-F]{32}$/.test(tag)) throw new Error(bad);
 const start=parseInt(tag.slice(8,24),16), length=parseInt(tag.slice(24,32),16);
 if(!Number.isSafeInteger(start) || start<48 || length<20 || length>64*1024*1024 || start+length>file.size-62)
  throw new Error(bad);
 const raw=new Uint8Array(await file.slice(start,start+length).arrayBuffer());
 checkCrc(raw,parseInt(tag.slice(32),16));
 const {book:info,pages:rows}=JSON.parse(new TextDecoder().decode(raw));
 if(!validLibrary(info) || !Array.isArray(rows) || rows.length!==info.count) throw new Error(bad);
 let last=0;
 for (const row of rows) {
  if (!Array.isArray(row) || row.length!==3 || !row.every(Number.isSafeInteger)) throw new Error(bad);
  const [offset,bytes,crc]=row;
  if (offset<last+30 || bytes<4 || bytes>128*1024*1024 || offset+bytes>start ||
      crc<0 || crc>0xffffffff) throw new Error(bad);
  last=offset+bytes;
 }
 return {info,rows,file};
}
async function readZipBytes(source,n) {
 const {rows,file}=source;
 const [offset,length,crc]=rows[n];
 const bytes=new Uint8Array(await file.slice(offset,offset+length).arrayBuffer());
 if(bytes.length!==length || bytes[0]!==255 || bytes[1]!==216) throw new Error('image');
 checkCrc(bytes,crc);
 return bytes.buffer;
}
async function filePage(n) {
 const bytes=await readZipBytes(fileSource,n);
 return new Blob([bytes],{type:'image/jpeg'});
}
// Only the current source descriptor (or a granted, read-only handle) lives
// here. Page bytes use the same edition keys as the offline LAN reader.
const libraryLaunch = location.pathname.endsWith('/library.html');
const handlePicker = window.isSecureContext && typeof window.showOpenFilePicker === 'function';
let selectingMode = 'direct', matchingBook = null, openingFile = false;
const sharedDownloads = $('downloads').onclick;
const sharedRetry = () => show(page,true);
function recentZip(value) {
 return new Promise((resolve,reject)=>{
  const open=indexedDB.open('idw.recent',1);
  open.onupgradeneeded=()=>open.result.createObjectStore('zip');
  open.onerror=()=>reject(open.error);
  open.onblocked=()=>reject(new Error('blocked'));
  open.onsuccess=()=>{
   const db=open.result;
   try {
    const tx=db.transaction('zip',value===undefined?'readonly':'readwrite');
    const table=tx.objectStore('zip');
    const op=value===undefined?table.get('current'):value===null?table.delete('current'):table.put(value,'current');
    tx.oncomplete=()=>resolve(op.result);
    tx.onabort=()=>reject(tx.error);
   } catch(e) {reject(e);}
   finally {db.close();}
  };
 });
}
function sameBook(a,b) {
 return a?.id===b?.id && a?.edition===b?.edition;
}
function fileNotice(msg) {
 if (app.hidden) $('message').textContent=msg;
 else if ($('offline').open) $('shelfNote').textContent=msg;
 else hint(msg);
}
function chooseArchive(mode='direct',match=null) {
 if (openingFile) return;
 if(shelf?.active || transferPort) {hint('请先暂停缓存，或另开一个文件阅读页。');return;}
 selectingMode=mode;
 matchingBook=match;
 const picker=$('zipPicker');
 picker.value='';
 picker.click();
}
async function chooseHandle() {
 if (!handlePicker || openingFile) return;
 try {
  const [handle]=await window.showOpenFilePicker({id:'idw-book',multiple:false,
   types:[{description:'IDW 漫画书库',accept:{'application/zip':['.zip']}}]});
  await acceptFile(await handle.getFile(),'handle',handle);
 } catch(e) {
  if (e.name!=='AbortError') fileNotice('浏览器未授予文件访问权限，请改用整套缓存。');
 }
}
async function startFile(source,record,mode) {
 const cached=mode==='cache';
 ++gen;
 release();
 unmountShelf();
 if ($('jump').open) $('jump').close();
 $('message').textContent='';
 $('shade').hidden=true;
 $('search').value='';
 $('list').replaceChildren();
 app.classList.remove('clean');
 page=chapter=undefined;
 travel=1;
 fileSource=source;
 $('shelfOpen').hidden=!cached;
 $('downloads').disabled=false;
 $('downloads').className='pill';
 $('downloads').textContent='打开 ZIP';
 $('downloads').onclick=cached?sharedDownloads:()=>chooseArchive();
 $('retry').textContent='重试';
 $('retry').onclick=sharedRetry;
 $('pickOther').textContent=cached?'选择其他 ZIP 并缓存':'打开其他 ZIP';
 $('pickOther').onclick=()=>chooseArchive(cached?'cache':'direct');
 $('cacheCurrent').hidden=cached;
 $('forgetZip').hidden=mode!=='handle';
 await enterLibrary(record.book,false,cached?record:null);
 if (!cached) {
  hint(mode==='handle'?'已记住文件 · 仅在本机读取':'文件直读 · '+parts.length+' 节 · '+book.count.toLocaleString()+' 页');
  return;
 }
 if (!source && shelf.saved.size<book.count) {
  $('retry').textContent='选原 ZIP 继续缓存';
  $('retry').onclick=()=>chooseArchive('cache',book);
  $('offline').showModal();
  drawShelf();
 } else if (source) {
  $('retry').textContent='重试';
  $('offline').showModal();
  drawShelf();
  if(shelf.saved.size===shelf.count) finishImport(shelf);
  else download(false);
 }
}
async function acceptFile(file,mode,handle=null,match=null) {
 if (!file || openingFile || shelf?.active || transferPort) return;
 openingFile=true;
 const action=$('selectZip');
 action.disabled=true;
 $('cacheZip').disabled=true;
 $('handleZip').disabled=true;
 let parsed=false;
 try {
  const source=await loadArchive(file);
  parsed=true;
  if (match && !sameBook(source.info,match)) {fileNotice('这不是上次的书库，请选择原来的 ZIP。');return;}
  const record={kind:mode,book:source.info,name:file.name,size:file.size};
  if (mode==='handle') record.handle=handle;
  if (mode!=='direct') {
   const previous=await recentZip();
   if(previous?.book && !sameBook(record.book,previous.book) &&
      !confirm('改为下次自动打开所选书库？原 ZIP 和已缓存的其他书库会保留。')) return;
   await recentZip(record);
   if (mode==='cache') {
    try {navigator.storage?.persist?.().catch(()=>{});} catch {}
   }
  }
  await startFile(source,record,mode);
 } catch(e) {
  const message=parsed?'浏览器存储不可用。请使用普通标签页，或选择「仅读取」。':
   e?.message?.startsWith('校验')?e.message:'请选择已完整下载的 IDW-Library.zip，无需解压。';
  fileNotice(message);
 } finally { action.disabled=$('cacheZip').disabled=$('handleZip').disabled=false; openingFile=false; }
}
function setupFiles() {
 $('selectZip').hidden=false;
 $('selectZip').onclick=()=>chooseArchive();
 $('pickOther').hidden=false;
 $('pickOther').onclick=()=>chooseArchive();
 $('zipPicker').onchange=event=>acceptFile(event.target.files?.[0],selectingMode,null,matchingBook);
 $('cacheCurrent').onclick=()=>{
  if (fileSource && confirm('在此浏览器缓存整套书库，额外占用约 '+sizeLabel(fileSource.file.size)+'。原 ZIP 保留，是否继续？')) acceptFile(fileSource.file,'cache');
 };
 $('forgetZip').onclick=async()=>{
  try {await recentZip(null);$('forgetZip').hidden=true;hint('已取消自动打开，原文件未修改。');}
  catch {hint('无法更新设置，请重试。');}
 };
 $('zipResume').onclick=()=>chooseArchive('cache',book);
}
async function restoreZip(checked,saved) {
 const heading=$('login').querySelector('h1'),intro=$('login').querySelector('p');
 const action=$('selectZip'), note=$('message');
 heading.textContent='我的漫画书库';
 intro.textContent='正在查找上次打开的书库…';
 action.hidden=true;
 $('selectZip').disabled=true;
 let record;
 try {record=await recentZip();} catch {}
 shellReady=await checked;
 $('selectZip').disabled=false;
 const message=shellReady?'可收藏本页，关掉浏览器后从同一浏览器打开。':'离线启动未就绪，请联网重新打开本页。';
 note.textContent=message;
 // A library already stored in this browser can be read without another copy.
 if (!record && libraryLaunch && validLibrary(saved)) {
  record={book:saved,name:saved.name,kind:'cache'};
 }
 if (record && validLibrary(record.book)) {
  if (record.kind==='cache') {
   try {
    await startFile(null,record,'cache');
    return;
   } catch {note.textContent='无法读取本机缓存，请重新选择 ZIP。';}
  }
  if (record.kind==='handle' && record.handle && handlePicker) {
   const handle=record.handle;
   const resume=async prompt=>{
    try {
     const access=await (prompt?handle.requestPermission({mode:'read'}):handle.queryPermission({mode:'read'}));
     if(access==='granted') {
      const next=await loadArchive(await handle.getFile());
      if(!sameBook(next.info,record.book)) throw new Error('changed');
      await startFile(next,record,'handle');
      return true;
     }
    } catch {note.textContent='原文件已更改或不可用，请重新选择。';}
    return false;
   };
   if(await resume(false)) return;
   $('grantZip').hidden=false;
   $('grantZip').textContent='继续阅读 · '+record.name;
   $('grantZip').onclick=()=>resume(true);
  }
 }
 heading.textContent='我的漫画书库';
 intro.textContent='选一次 ZIP，整套缓存在这台设备，下次直接回到上次阅读的位置。请预留与 ZIP 大小相近的额外空间。';
 $('cacheZip').hidden=false;
 $('cacheZip').onclick=()=>chooseArchive('cache');
 $('handleZip').hidden=!handlePicker;
 $('handleZip').onclick=chooseHandle;
 action.hidden=false;
 action.className='pill';
 action.textContent='仅读取 · 不额外缓存';
}
function zipStatus(s,done) {
 $('offlineTitle').textContent='我的漫画书库';
 if (s.sourceBytes && !done) $('shelfBytes').textContent=sizeLabel(s.bytes)+' / '+sizeLabel(s.sourceBytes);
 $('eraseShelf').textContent='清除此书库的本机缓存';
 $('saveIssue').hidden=true;
 $('saveAll').hidden=done || !fileSource;
 $('saveAll').textContent=s.active?'暂停缓存':'继续缓存';
 $('zipResume').hidden=done || !!fileSource;
 $('shelfState').textContent=done?(shellReady?'离线就绪':'整套已缓存'):s.active?'正在缓存 '+Math.floor(s.saved.size*100/s.count)+'%':'尚未缓存完整';
 $('shelfNote').textContent=s.note || (done?'以后从同一浏览器打开此页即可续读，原 ZIP 可以保留在「文件」中。':
 s.active?'直接从 ZIP 读取，请保持浏览器在前台。可以收起此面板继续阅读。':
 fileSource?'点「继续缓存」补齐剩余页面。':'重新选择同一个 ZIP 续存，已有页面会跳过。');
 $('offlineHelp').textContent=(shellReady?'建议将本页加入收藏。':'离线启动未就绪，请联网重开本页。')+
 '清理网站数据会移除缓存和进度，原 ZIP 不受影响。';
}
