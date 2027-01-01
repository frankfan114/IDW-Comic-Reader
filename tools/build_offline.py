"""Assemble the public Safari reader. Only the named files are deployable."""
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
    page = html.encode('utf-8')
    version = hashlib.sha256(page).hexdigest()
    worker = source('OfflineWorker.js').replace('__SHELL_VERSION__', version)
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / 'index.html').write_bytes(page)
    (OUT / 'download.html').write_bytes(page)
    (OUT / 'files.html').write_bytes(page)
    (OUT / 'sw.js').write_bytes(worker.encode('utf-8'))
    print(f'Offline reader {version[:12]} built in {OUT}')


if __name__ == '__main__':
    build()
