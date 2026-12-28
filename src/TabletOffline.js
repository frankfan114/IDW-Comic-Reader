// Only an explicit tap writes full pages. Both stores are committed together;
// interrupted transfers leave complete pages that can be reused on the next run.
let shelf = null;
function openShelf() {
 return new Promise((resolve,reject) => {
  const request = indexedDB.open('idw.offline',1);
  const timeout = setTimeout(() => reject(new Error('blocked')),5000);
  request.onupgradeneeded = () => {
   request.result.createObjectStore('pages');
   request.result.createObjectStore('sizes');
  };
  request.onerror = () => { clearTimeout(timeout); reject(request.error); };
  request.onsuccess = () => {
   clearTimeout(timeout);
   const db = request.result;
   db.onversionchange = () => db.close();
   resolve(db);
  };
 });
}
function transact(s,stores,mode,run) {
 return new Promise((resolve,reject) => {
  const tx = s.db.transaction(stores,mode);
  let result;
  tx.oncomplete = () => resolve(result && result.result);
  tx.onabort = () => reject(tx.error || new Error('storage'));
  try { result = run(tx); }
  catch(e) { tx.abort(); reject(e); }
 });
}
function slot(s,n) { return [s.id,s.edition,n]; }
function pageRange(s) { return IDBKeyRange.bound(slot(s,0),slot(s,s.count-1)); }
function sizeLabel(bytes) {
 if (bytes >= 1e9) return (bytes/1e9).toFixed(2)+' GB';
 return (bytes/1e6).toFixed(1)+' MB';
}
async function scanShelf(s) {
 const sizes = new Map();
 await transact(s,['sizes'],'readonly',tx => {
  const table = tx.objectStore('sizes'), range = pageRange(s);
  const keys = table.getAllKeys(range), lengths = table.getAll(range);
  lengths.onsuccess = () => keys.result.forEach((k,i) => sizes.set(k[2],lengths.result[i]));
 });
 s.saved = sizes;
 s.bytes = Array.from(sizes.values()).reduce((a,b)=>a+b,0);
}
function unmountShelf() {
 const s = shelf;
 shelf = null;
 if (s) { s.cancel?.abort(); s.db?.close(); }
 if ($('offline').open) $('offline').close();
}
async function mountShelf(data) {
 unmountShelf();
 const s = shelf = {id:data.id,edition:data.edition,count:data.count,bytes:0,saved:new Map(),
  db:null,ready:false,active:false,note:'',failed:false,cancel:null};
 try {
  if (!data.edition) throw new Error('library');
  s.db = await openShelf();
  if (s !== shelf) { s.db.close(); return; }
  await scanShelf(s);
  s.ready = true;
 } catch(e) {
  s.note = e.message === 'library' ? '电脑未能核对书库，请检查源文件。' :
   '无法使用浏览器存储。请使用普通 Safari 标签页并允许保存网站数据。';
 }
 drawShelf();
}
function stored(n) { return !!shelf?.ready && shelf.saved.has(n); }
function completePart(part) {
 if (!part || !shelf?.ready) return false;
 for (let i=part.start;i<=part.end;i++) if (!stored(i)) return false;
 return true;
}
async function offlinePage(n) {
 const s = shelf;
 if (!stored(n)) return null;
 try {
  const bytes = await transact(s,['pages'],'readonly',tx=>tx.objectStore('pages').get(slot(s,n)));
  if (bytes && bytes.byteLength === s.saved.get(n)) return new Blob([bytes],{type:'image/jpeg'});
  s.bytes -= s.saved.get(n) || 0;
  s.saved.delete(n);
  drawShelf();
 } catch { s.note = '无法读取离线页，请重新连接电脑后继续下载。'; drawShelf(); }
 return null;
}
function drawShelf() {
 const s = shelf;
 if (!s || !book) return;
 const total = s.count, n = s.saved.size, pct = Math.floor(n*100/total);
 const done = n === total;
 $('transferBox').hidden = portable;
 $('transfer').disabled = s.active || s.erasing;
 if (!portable && s.active) $('transferNote').textContent = '想关掉 Safari 后也能读？先暂停下载，再点「转入离线版」。';
 $('downloads').classList.toggle('done',done);
 $('downloads').textContent = done ? '✓ 已下载' : s.active ? '↓ '+pct+'%' : n ? '↓ 续传' : '↓ 下载';
 $('offlineSummary').textContent = !s.ready ? '查看状态' : done ? '✓ 已全部下载' :
  s.active ? '下载中 '+pct+'%' : n ? n+' 页已下载' : '下载全部 ›';
 if (!$('offline').open) return;
 $('shelfName').textContent = book.name+' · '+parts.length+' 节';
 $('shelfState').textContent = !s.ready ? '暂时无法下载' : done ? '已全部下载' :
  s.active ? '下载中  '+pct+'%' : n ? '已下载  '+pct+'%' : '下载到这台设备';
 $('shelfMeter').max = total;
 $('shelfMeter').value = n;
 $('shelfCount').textContent = n.toLocaleString()+' / '+total.toLocaleString()+' 页';
 $('shelfBytes').textContent = '已存 '+sizeLabel(s.bytes);
 const estimate = book.sourceBytes ? '源文件约 '+sizeLabel(book.sourceBytes)+'，请预留额外空间。' : '';
 $('shelfNote').textContent = s.note || (done ? '所有章节都已保存在本机，可以关闭电脑。阅读进度仅保存在本机。' :
  s.active ? '可以关闭此面板继续阅读。暂停后可接着下载。' :
  estimate+'从当前章节开始下载，漫画和进度仅保存在此浏览器。');
 $('saveAll').disabled = !s.ready || done || s.erasing;
 $('saveAll').textContent = s.active ? '暂停下载' : done ? '✓ 下载完成' : n ? '继续下载全部' : '下载全部';
 $('saveIssue').hidden = !s.ready || done || s.active || !chapter;
 $('saveIssue').disabled = s.erasing || completePart(chapter);
 $('saveIssue').textContent = completePart(chapter) ? '本章已下载' : '只下载当前章节';
 $('eraseShelf').disabled = !s.ready || s.active || s.erasing;
 if (portable) portableStatus(s,done);
}
function refreshDownloads() {
 drawShelf();
 if (book && !$('shade').hidden && tab) list(tab,false);
}
async function savePage(s,n,signal) {
 const controller = new AbortController();
 const stop = () => controller.abort();
 signal.addEventListener('abort',stop);
 const timeout = setTimeout(stop,60000);
 try {
  const bytes = portable ? await receivePage(n,controller.signal) :
   await (await api('/page/'+n,null,controller.signal)).arrayBuffer();
  if (signal.aborted || s !== shelf) return;
  const b = new Uint8Array(bytes);
  if (b.length < 4 || b[0] !== 255 || b[1] !== 216 || b[b.length-2] !== 255 || b[b.length-1] !== 217)
   throw new Error('image');
  await transact(s,['pages','sizes'],'readwrite',tx => {
   tx.objectStore('pages').put(bytes,slot(s,n));
   tx.objectStore('sizes').put(bytes.byteLength,slot(s,n));
  });
  s.bytes += bytes.byteLength - (s.saved.get(n) || 0);
  s.saved.set(n,bytes.byteLength);
  if (portable && page===n && !$('problem').hidden) show(n,true);
  drawShelf();
 } finally {
  clearTimeout(timeout);
  signal.removeEventListener('abort',stop);
 }
}
async function download(onlyChapter) {
 const s = shelf;
 if (!s?.ready || s.active || s.erasing || !chapter || (portable && !transferPort)) return;
 const first = chapter.start;
 const total = onlyChapter ? chapter.end-first+1 : s.count;
 const cancel = s.cancel = new AbortController();
 let step = 0, failures = 0;
 s.active = true;
 s.note = '';
 drawShelf();
 async function worker() {
  while (!cancel.signal.aborted && s === shelf && step < total) {
   const n = (first+step++)%s.count;
   if (s.saved.has(n)) continue;
   for (let attempt=0;attempt<3;attempt++) {
    if (cancel.signal.aborted || s !== shelf) return;
    try { await savePage(s,n,cancel.signal); break; }
    catch(e) {
     if (cancel.signal.aborted || s !== shelf) return;
     if (e.name === 'QuotaExceededError' || e.name === 'InvalidStateError' || e.message === 'auth' ||
         e.name === 'UnknownError' || e.name === 'SecurityError') {
      s.note = e.message === 'auth' ? '共享已重启。连接恢复后点继续下载。' : '浏览器存储不足或不可用。已下载的页面会保留，请检查剩余空间。';
      cancel.abort(); return;
     }
     if (attempt === 2) {
      if (e.message === 'read' || e.message === 'image') { failures++; break; }
      s.note = '连接中断，下载已暂停。连接电脑后点继续下载。';
      cancel.abort(); return;
     }
     await new Promise(resolve=>setTimeout(resolve,600*(attempt+1)));
    }
   }
  }
 }
 try {
  await Promise.all([worker(),worker()]);
  if (s !== shelf) return;
  await scanShelf(s);
  if (!s.note && failures) s.note = failures+' 页暂未下载成功，点继续下载重试。';
  if (!s.note && !cancel.signal.aborted && onlyChapter) s.note = '本章已下载，可以离线阅读。';
 } catch { s.note = '无法核对本机存储。请检查剩余空间并重试。'; }
 finally {
  if (s === shelf) {
   s.active = false;
   s.cancel = null;
   refreshDownloads();
   if (portable) finishImport(s);
   else if (s.saved.size === s.count) hint('全部漫画已下载 · 离线时请保留此标签页');
  }
 }
}
$('downloads').onclick = $('shelfOpen').onclick = async () => {
 $('offline').showModal();
 drawShelf();
 const s = shelf;
 if (s?.ready && !s.active) {
  try { await scanShelf(s); } catch {}
  drawShelf();
 }
};
$('offlineClose').onclick = () => $('offline').close();
$('saveAll').onclick = () => {
 if (shelf?.active) { shelf.note='已暂停，点击继续下载即可续传。'; shelf.cancel?.abort(); }
 else download(false);
};
$('saveIssue').onclick = () => download(true);
$('eraseShelf').onclick = async () => {
 const s=shelf;
 if (!s?.ready || s.active || s.erasing || !confirm('移除这台设备中本书库所有版本的离线页？电脑上的文件和阅读进度不受影响。')) return;
 s.erasing=true;
 drawShelf();
 try {
  const range = IDBKeyRange.bound([s.id],[s.id,[]]);
  await transact(s,['pages','sizes'],'readwrite',tx => {
   tx.objectStore('pages').delete(range);
   tx.objectStore('sizes').delete(range);
  });
  s.saved.clear();
  s.bytes=0;
  s.note='本机离线页已移除。';
 } catch { s.note='未能移除离线页，请稍后重试。'; }
 finally { s.erasing=false; refreshDownloads(); }
};

// LAN transfer. Only the tab opened by this button may claim the channel.
// Keep the LAN credential and all file paths on this side of the bridge.
const portableReader = 'https://frankfan114.github.io/IDW-Comic-Reader/';
let endTransfer = null;
$('transfer').onclick = () => {
 if (!book || shelf?.active) return;
 endTransfer?.();
 const source = book;
 const target = new URL(portableReader);
 const nonce = Array.from(crypto.getRandomValues(new Uint8Array(16)),v=>v.toString(16).padStart(2,'0')).join('');
 target.hash = 'receive='+nonce;
 const child = window.open(target.href,'_blank');
 const note = $('transferNote');
 if (!child) { note.textContent = '请允许弹出窗口后再点一次。'; return; }
 note.textContent = '在新标签页确认导入。传输结束前请保留这两个标签页。';
 let channel, busy = 0;
 const controller = new AbortController();
 const stop = () => {
  clearInterval(watch);
  clearInterval(hello);
  controller.abort();
  window.removeEventListener('message',ready);
  channel?.close();
  endTransfer = null;
 };
 const ready = event => {
  if (event.origin !== target.origin || event.source !== child ||
      event.data?.ready !== nonce || source !== book) return;
  window.removeEventListener('message',ready);
  clearInterval(hello);
  const {port1,port2} = new MessageChannel();
  channel = port1;
  port1.onmessage = async ({data}) => {
   if (data?.done) {
    note.textContent = '离线版已收到整套书库。请在新页面收藏离线版网址。';
    stop();
    return;
   }
   const {n,request} = data || {};
   if (!Number.isSafeInteger(n) || n<0 || n>=source.count || !Number.isSafeInteger(request) ||
       source!==book || busy>=4 || controller.signal.aborted) return;
   busy++;
   try {
    const blob = stored(n) && await offlinePage(n);
    const bytes = blob ? await blob.arrayBuffer() :
     await (await api('/page/'+n,null,controller.signal)).arrayBuffer();
    if (book===source && !controller.signal.aborted) port1.postMessage({request,n,bytes},[bytes]);
   } catch(e) {
    port1.postMessage({request,n,error:e.message==='auth'?'auth':'read'});
   } finally { busy--; }
  };
  child.postMessage({nonce,library:{...source,position:page}},target.origin,[port2]);
 };
 let retries=0;
 const hello = setInterval(()=>{
  if (++retries>100) {
   note.textContent='离线版未响应。请确认两个标签页都在同一浏览器后重试。';
   stop();
  } else child.postMessage({hello:true,nonce},target.origin);
 },300);
 const watch = setInterval(()=>{
  if (child.closed || source!==book) {
   note.textContent = '传输结束。重新打开离线版可接着导入。';
   stop();
  }
 },2500);
 endTransfer = stop;
 window.addEventListener('message',ready);
};
