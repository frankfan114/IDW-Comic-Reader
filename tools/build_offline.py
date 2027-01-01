"""Assemble the public offline reader. Only the named files are deployable."""
import hashlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "bin" / "offline-site"


def source(name):
    return (ROOT / 'src' / name).read_text(encoding="utf-8-sig")


def build():
    html = source('Tablet.html')
    storage, marker, _ = source('TabletOffline.js').partition('// LAN transfer.')
    assert marker and html.count('/* Offline module */') == 1
    policy = ("default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; "
              "img-src blob: data:; worker-src 'self'; connect-src 'none'; base-uri 'none'; form-action 'none'")
    html = html.replace('<!-- Offline head -->',
                        f'<meta http-equiv="Content-Security-Policy" content="{policy}">\n'
                        '<meta name="referrer" content="no-referrer">')
    html = html.replace('IDW漫画阅读器</title>', 'IDW漫画阅读器 · 离线版</title>')
    html = html.replace('<meta name="apple-mobile-web-app-capable" content="yes">', '')
    html = html.replace('const portable = false;', 'const portable = true;')
    html = html.replace('/* Offline module */', storage + source('FileReader.js') + source('Portable.js'))
    html = html.replace('<p id="message"', '<button type="button" id="importNow" class="primary" hidden></button>\n  <p id="message"')
    html = html.replace('class="offlineHelp"', 'id="offlineHelp" class="offlineHelp"')
    # Never ask for pairing credentials on the public site or ship the LAN login client.
    def omit(start, end, replacement=""):
        nonlocal html
        i = html.index(start)
        j = html.index(end, i + len(start))
        html = html[:i] + replacement + html[j:]

    omit('<h1>连接电脑书库', '<button id="selectZip"',
         '<h1>Safari 离线版</h1><p>正在打开本机书库…</p>\n  ')
    omit(' <dialog id="fileDialog"', ' <dialog id="offline"')
    omit("async function api(", "// Only an explicit tap")
    omit("function disconnect(note)", "function failed(e)")
    omit("// The long-lived cookie", "function hint(")
    omit("$('login').onsubmit = e =>", "$('menu').onclick =")
    html = html.replace(" if (e.message === 'auth') return rejoin();", "")
    html = html.replace("if (portable) openPortable(); else connect();", "openPortable();")
    html = html.replace("let scan = location.hash.slice(1), token = read('sessionStorage','idw.session') || '',",
                        "let scan = location.hash.slice(1),")
    assert not any(word in html for word in ('Authorization', '/pair', '/device/', 'idw.session'))
    assert 'window.open(' not in html and 'const portable = true;' in html
    # Older installed workers own index.html. A dedicated landing path lets a
    # one-tap request reach this client, then restores the canonical bookmark.
    html = html.replace("if (location.hash) history.replaceState(null,'',location.pathname);",
                        "if (location.hash || location.pathname.endsWith('/download.html')) "
                        "history.replaceState(null,'',new URL('./',location.href).pathname);")
    assert 'downloadAll===true' in html and "new URL('./',location.href).pathname" in html
    html = html.replace('<button id="saveFile" class="primary">', '<button id="saveFile" class="primary" hidden>')
    assert 'id="zipPicker"' in html and "function loadArchive(" in html and "requestArchive()" not in html
    html = html.replace('<button id="selectZip"', '''
  <button type="button" id="grantZip" class="primary" hidden></button>
  <button type="button" id="cacheZip" class="primary" hidden>选择 ZIP 并缓存整套</button>
  <button type="button" id="handleZip" class="pill" hidden>记住原文件 · 无需复制</button>
  <button id="selectZip"''')
    html = html.replace('<button id="saveIssue"', '<button id="zipResume" class="primary" hidden>选择原 ZIP 继续缓存</button><button id="saveIssue"')
    html = html.replace('<div class="row tabs">', '''<button id="cacheCurrent" class="pill" hidden>缓存整套，下次直接续读</button>
   <button id="forgetZip" class="pill" hidden>取消记住此文件</button>
   <div class="row tabs">''')
    html = html.replace('</style>', '''#cacheCurrent,#forgetZip{margin:0 14px 8px}
#grantZip{white-space:normal;overflow-wrap:anywhere}
#login #message{color:var(--muted);font-size:14px}
#login p{line-height:1.65}
</style>''')
    html = html.replace('Safari 离线版','离线阅读器').replace('Safari 在前台','浏览器在前台')
    html = html.replace('普通 Safari 窗口','普通浏览器窗口').replace('Safari 个人收藏','浏览器收藏夹')
    html = html.replace('这页还未导入。请在目录中选已保存的章节，或回到电脑提供的地址点「下载全部」补齐。','这页尚未缓存，请在离线书库中补齐缺页。')
    assert 'id="cacheZip"' in html and 'function restoreZip(' in html
    page = html.encode('utf-8')
    version = hashlib.sha256(page).hexdigest()
    worker = source('OfflineWorker.js').replace('__SHELL_VERSION__', version)
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / 'index.html').write_bytes(page)
    (OUT / 'download.html').write_bytes(page)
    (OUT / 'files.html').write_bytes(page)
    (OUT / 'library.html').write_bytes(page)
    (OUT / 'sw.js').write_bytes(worker.encode('utf-8'))
    print(f'Offline reader {version[:12]} built in {OUT}')


if __name__ == '__main__':
    build()
