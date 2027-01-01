// Only this project's public interface belongs in Cache Storage.
// Comics are stored separately in IndexedDB and are never fetched by this worker.
const scope = self.registration.scope;
const prefix = 'idw-reader-shell:'+scope+':';
const version = prefix+'5e515af1c4dc9eecca398821863d78147e70025fe184ecf7971857ebee8f1583';
const home = new URL('index.html',scope).href;
self.addEventListener('install',event=>event.waitUntil((async()=>{
 const cache=await caches.open(version);
 const response=await fetch(home,{cache:'reload',redirect:'error'});
 if (!response.ok || !response.headers.get('Content-Type')?.includes('text/html')) throw new Error('No reader');
 const hash=await crypto.subtle.digest('SHA-256',await response.clone().arrayBuffer());
 if (Array.from(new Uint8Array(hash),v=>v.toString(16).padStart(2,'0')).join('')!=='5e515af1c4dc9eecca398821863d78147e70025fe184ecf7971857ebee8f1583')
  throw new Error('Site update still in progress');
 await cache.put(home,response);
 await self.skipWaiting();
})()));
self.addEventListener('activate',event=>event.waitUntil((async()=>{
 for(const k of await caches.keys()) if(k.startsWith(prefix) && k!==version) await caches.delete(k);
 await self.clients.claim();
})()));
self.addEventListener('message',event=>{
 if((event.data==='check' || event.data==='check-library') && event.ports[0]) event.waitUntil((async()=>{
  const cache=await caches.open(version);
  event.ports[0].postMessage(!!(await cache.match(home)));
 })());
});
self.addEventListener('fetch',event=>{
 if(event.request.method!=='GET' || event.request.mode!=='navigate') return;
 const url=new URL(event.request.url); url.search=''; url.hash='';
 if(url.href!==scope && url.href!==home && url.href!==new URL('files.html',scope).href && url.href!==new URL('library.html',scope).href) return;
 event.respondWith((async()=>{
  const cache=await caches.open(version);
  return await cache.match(home) || fetch(event.request);
 })());
});
