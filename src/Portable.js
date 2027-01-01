// This file replaces the LAN sender in the standalone site build.
let transferPort = null, requestSerial = 0, shellReady = false;
const waiting = new Map();
const manifestKey = 'idw.portable.library.v1';
function receivePage(n,signal) {
 if (shelf?.fromZip && fileSource) return readZipBytes(fileSource,n);
 return new Promise((resolve,reject)=>{
  if (!transferPort || signal.aborted) return reject(new Error('bridge'));
  const request = ++requestSerial;
  const abort = () => { waiting.delete(request); reject(new Error('bridge')); };
  signal.addEventListener('abort',abort,{once:true});
  waiting.set(request,reply=>{
   signal.removeEventListener('abort',abort);
   if (reply.n!==n || !(reply.bytes instanceof ArrayBuffer)) reject(new Error(reply.error==='auth'?'auth':'read'));
   else resolve(reply.bytes);
  });
  transferPort.postMessage({request,n});
 });
}
function validLibrary(data) {
 if (!data || !/^[A-F0-9]{24}$/.test(data.id) || !/^[A-F0-9]{64}$/.test(data.edition) ||
     typeof data.name!=='string' || !Number.isSafeInteger(data.count) || data.count<1 || data.count>1000000 ||
     !Number.isSafeInteger(data.position) || data.position<0 || data.position>=data.count ||
     !Array.isArray(data.parts) || data.parts.length>data.count) return false;
 let i=0;
 for (const p of data.parts) {
  if (!p || typeof p.title!=='string' || p.start!==i ||
      !Number.isSafeInteger(p.end) || p.end<i || p.end>=data.count ||
      ![p.series,p.era,p.moment,p.lane].every(t=>t==null || typeof t==='string')) return false;
  i=p.end+1;
 }
 return i===data.count;
}
function portableStatus(s,done) {
 if (s.fromZip) return zipStatus(s,done);
 $('zipResume').hidden=true;
 $('offlineTitle').textContent = '本机书库';
 $('eraseShelf').textContent = '移除此书库的离线页';
 $('saveIssue').hidden = true;
 $('saveAll').hidden = done || !transferPort;
 $('saveAll').textContent = s.active ? '暂停下载' : '继续下载';
 $('shelfState').textContent = done ? (shellReady ? '离线就绪' : '页面已保存') :
  s.active ? '正在下载 '+Math.floor(s.saved.size*100/s.count)+'%' : '已下载 '+s.saved.size+' 页';
 $('shelfNote').textContent = s.note || (done ? '全部章节已在这台设备上。' :
  s.active ? '保存到这台设备。请保持电脑唤醒、Safari 在前台，下载完成前保留两个标签页。' :
  '回到电脑提供的地址点「存到 Safari」即可补齐缺页。');
 $('offlineHelp').textContent = shellReady ?
  '把本页加入 Safari 个人收藏。断网后从同一浏览器的收藏打开。清除网站数据会删除书库。' :
  '离线启动尚未就绪，请联网重新打开本网址，检查 Safari 是否允许保存网站数据。';
}
function finishImport(s) {
 if (s.saved.size!==s.count) return;
 if (s.fromZip) {
  fileSource=null;
  $('zipPicker').value='';
  $('retry').textContent='重试';
  $('retry').onclick=sharedRetry;
 }
 if ($('problem').hidden===false && stored(page)) show(page,true);
 s.note='';
 drawShelf();
 transferPort?.postMessage({done:true});
 transferPort?.close();
 transferPort = null;
 hint(shellReady ? '离线就绪 · 请收藏本页' : '书页已保存，请检查离线启动状态');
}
async function enterLibrary(data,receiving,zip=null) {
 book=data;
 parts=book.parts;
 key='idw.progress.'+book.id;
 follow=read('localStorage',key+'.route')==='series' && !!parts[0].series;
 if (!fileSource || zip) {
  await mountShelf(data);
  if (!shelf.ready) throw new Error(shelf.note);
  if(zip) {
   shelf.fromZip=true;
   shelf.sourceBytes=zip.size;
   drawShelf();
  }
 }
 if (receiving) {
  const text=JSON.stringify(data);
  store('localStorage',manifestKey,text);
  if (read('localStorage',manifestKey)!==text) throw new Error('无法保存书库目录，请检查 Safari 的网站存储空间。');
 }
 $('pair').hidden=true;
 app.hidden=false;
 $('series').hidden=$('peers').hidden=$('route').hidden=!parts[0].series;
 $('route').textContent=follow ? '同系列连读' : '按指南连读';
 $('leave').hidden=$('forget').hidden=true;
 $('transferBox').hidden=true;
 hintDevice=shellReady?'离线版 · 本机进度':'离线启动未就绪，请联网检查';
 startProgress();
 if (receiving) {
  $('offline').showModal();
  drawShelf();
  if (shelf.saved.size===shelf.count) finishImport(shelf);
  else download(false);
 }
}
async function checkShell() {
 if (!('serviceWorker' in navigator) || !window.isSecureContext) return false;
 try {
  const ready=async()=>{
   // A cold offline launch should not have to wait for a failed network update.
   const existing=await navigator.serviceWorker.getRegistration('./');
   if (!existing?.active) await navigator.serviceWorker.register('./sw.js',{scope:'./',updateViaCache:'none'});
   const reg=await navigator.serviceWorker.ready;
   if (!reg.active || reg.scope!==new URL('./',location.href).href) return false;
   // An older worker may already cover this origin but not the new launch URL.
   // Verify the actual route before claiming it will work without a network.
   const probe=worker=>new Promise(resolve=>{
    const {port1,port2}=new MessageChannel();
    const stop=ok=>{clearTimeout(timer);port1.close();resolve(ok);};
    const timer=setTimeout(()=>stop(false),1200);
    port1.onmessage=e=>stop(e.data===true);
    worker.postMessage(libraryLaunch?'check-library':'check',[port2]);
   });
   const first=reg.active;
   if(await probe(first)) return true;
   if (!libraryLaunch) return false;
   await reg.update();
   for(let i=0;i<30 && reg.active===first;i++) await new Promise(r=>setTimeout(r,180));
   const verified=reg.active && await probe(reg.active);
   return verified;
  };
  return await Promise.race([ready(),new Promise(resolve=>setTimeout(()=>resolve(false),12000))]);
 } catch { return false; }
}
async function openPortable() {
 $('login').onsubmit=e=>e.preventDefault();
 $('saveFile').hidden=true;
 setupFiles();
 const heading=$('login').querySelector('h1'), intro=$('login').querySelector('p');
 const action=$('importNow'), note=$('message');
 const query=new URLSearchParams(scan), nonce=query.get('receive');
 const direct=query.get('all')==='1';
 heading.textContent='离线阅读器';
 intro.textContent='正在检查离线启动组件…';
 let saved=null;
 try { saved=JSON.parse(read('localStorage',manifestKey)); } catch {}
 const linked=window.opener && /^[0-9a-f]{32}$/.test(nonce);
 const checked=checkShell();
 const problem=e=>{note.textContent=e.message || '无法读取本机书库，请检查 Safari 的网站存储设置。';};
 if (libraryLaunch || location.pathname.endsWith('/files.html')) {
  await restoreZip(checked,saved);
  return;
 }
 if (!linked) {
  let recent=null;
  try {recent=await recentZip();} catch {}
  if(!validLibrary(saved) && recent && validLibrary(recent.book)) { await restoreZip(checked,saved); return; }
  shellReady=await checked;
  if (validLibrary(saved)) {
   try { await enterLibrary(saved,false); } catch(e) { problem(e); }
  } else {
   intro.textContent='选择电脑阅读器生成的 ZIP 直接阅读。也可从电脑的局域网页面下载至 Safari。';
   note.textContent=shellReady ? '离线启动已就绪，等待下载书库。' : '请保持联网，允许使用网站数据后重新打开。';
  }
  return;
 }
 $('selectZip').hidden=true;
 intro.textContent='等候局域网站点的书库清单…';
 const timeout=setTimeout(()=>{ note.textContent='未连接原标签页。请允许弹出窗口，并从局域网页面重试。'; },18000);
 const hello=event=>{
  if (event.source!==window.opener || event.data?.nonce!==nonce ||
      !/^http:\/\/(?:10\.\d+|127\.\d+|192\.168|169\.254|172\.(?:1[6-9]|2\d|3[01]))\.\d+\.\d+(?::\d+)?$/.test(event.origin)) return;
  if (event.data.hello) {
   event.source.postMessage({ready:nonce},event.origin);
   return;
  }
  if (!event.ports[0] || !validLibrary(event.data.library)) return;
  clearTimeout(timeout);
  window.removeEventListener('message',hello);
  const incoming=event.data.library, port=event.ports[0];
  const sameEdition=saved?.edition===incoming.edition && saved?.id===incoming.id;
  // The click in the paired reader authorized this library. Never silently
  // replace the active catalog when a different source or edition connects.
  const previous=read('localStorage',manifestKey+'.source');
  const automatic=direct && event.data.downloadAll===true &&
   (!saved || (sameEdition && (!previous || previous===event.origin)));
  heading.textContent=incoming.name;
  intro.textContent='来自 '+event.origin+' 的 '+incoming.parts.length+' 节 · '+incoming.count.toLocaleString()+' 页。'+
   (sameEdition?'仅补齐缺页，保留本机进度。':(saved?'接收后会切换当前书库。':'')+
   '请为本机书库预留约 '+sizeLabel(incoming.sourceBytes)+' 和额外空间。')+' 漫画不上传。';
  note.textContent='正在检查离线启动…';
  checked.then(ok=>{
   shellReady=ok;
   if (!ok) {note.textContent='无法启用离线启动。请使用普通浏览器窗口，保持联网后从局域网页面重试。';return;}
   note.textContent='正在准备下载，请保留两个标签页。';
   action.textContent=saved && !sameEdition?'切换书库并下载':'继续下载';
   action.onclick=async()=>{
    action.disabled=true;
    transferPort=port;
    port.onmessage=({data})=>{
     const answer=waiting.get(data?.request);
     if (answer) { waiting.delete(data.request); answer(data); }
    };
    try { navigator.storage?.persist?.().catch(()=>{}); } catch {}
    try {
     await enterLibrary(incoming,true);
     store('localStorage',manifestKey+'.source',event.origin);
    } catch(e) { problem(e); action.hidden=false; action.disabled=false; }
   };
   if (automatic) action.onclick();
   else {
    note.textContent=saved ? '来源或书库已改变，请确认后再下载。' : '请确认下载到此设备。';
    action.hidden=false;
   }
  });
 };
 window.addEventListener('message',hello);
}
