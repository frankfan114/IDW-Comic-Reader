// The picker grants access to one File for this tab. Keep the index in
// memory and read only requested JPEG ranges. No IndexedDB import.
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
async function filePage(n) {
 const {rows,file}=fileSource;
 const [offset,length,crc]=rows[n];
 const bytes=new Uint8Array(await file.slice(offset,offset+length).arrayBuffer());
 if(bytes.length!==length || bytes[0]!==255 || bytes[1]!==216) throw new Error('image');
 checkCrc(bytes,crc);
 return new Blob([bytes],{type:'image/jpeg'});
}
function chooseArchive() {
 if(shelf?.active || transferPort) {hint('请先完成下载，或另外打开文件阅读页。');return;}
 const picker=$('zipPicker');
 picker.value='';
 picker.click();
}
function setupFiles() {
 $('selectZip').hidden=false;
 $('selectZip').onclick=chooseArchive;
 $('pickOther').hidden=false;
 $('pickOther').onclick=chooseArchive;
 $('zipPicker').onchange=async event=>{
  const file=event.target.files?.[0];
  if(!file) return;
  const action=$('selectZip');
  action.disabled=true;
  action.textContent='正在核对书库…';
  try {
   const next=await loadArchive(file);
   if (transferPort || shelf?.active) return;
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
   fileSource=next;
   $('shelfOpen').hidden=true;
   $('downloads').textContent='打开 ZIP';
   $('downloads').disabled=false;
   $('downloads').onclick=chooseArchive;
   $('downloads').className='pill';
   $('pickOther').textContent='打开其他 ZIP';
   await enterLibrary(next.info,false);
   hint('文件直读 · '+parts.length+' 节 · '+book.count.toLocaleString()+' 页');
  } catch (e) {
   const message=e?.message?.startsWith('校验')?e.message:'请选择已完整下载的 IDW-Library.zip，无需解压。';
   if (app.hidden) $('message').textContent=message; else alert(message);
  } finally { action.disabled=false; action.textContent='从“文件”打开 ZIP'; }
 };
}
