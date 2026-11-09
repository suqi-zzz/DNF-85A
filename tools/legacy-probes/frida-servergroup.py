import frida, sys, time

EXE = r'D:\网单\DNF\85A\DNF\Run\DNF.exe'
CWD = r'D:\网单\DNF\85A\DNF\Run'
ARG = r'1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030'

SCRIPT = r'''
function dump(addr, n) {
    try {
        var buf = addr.readByteArray(n);
        if (!buf) return '';
        var arr = new Uint8Array(buf);
        var s = '';
        for (var k = 0; k < arr.length; k++) {
            var b = arr[k];
            s += (b >= 32 && b < 127) ? String.fromCharCode(b) : '.';
        }
        return s;
    } catch (e) { return '<fail>'; }
}

setTimeout(function() {
    // 1) 找中文服务器名（UTF-16LE）: 卡恩 / 狄瑞吉 / 希洛克
    var pats = [
        ['卡恩-utf16',  '61 53 69 60'],
        ['狄瑞吉-utf16', 'c4 72 5e 74 09 54'],
        ['希洛克-utf16', '0c 5e 6b 6d 4b 5f'],
        ['cain-ascii',  '63 61 69 6e']
    ];
    for (var p = 0; p < pats.length; p++) {
        var label = pats[p][0], pat = pats[p][1];
        var ranges = Process.enumerateRanges('r--');
        var shown = 0;
        for (var i = 0; i < ranges.length && shown < 6; i++) {
            var r = ranges[i];
            if (r.size > 256 * 1024 * 1024) continue;
            try {
                var m = Memory.scanSync(r.base, r.size, pat);
                for (var j = 0; j < m.length && shown < 6; j++) {
                    send({label: label, addr: m[j].address.toString(), ctx: dump(m[j].address.add(-16), 96)});
                    shown++;
                }
            } catch (e) {}
        }
        send({msg: label + ' done, shown=' + shown});
    }
    send({msg: 'all done'});
}, 22000);
'''

def on_message(msg, data):
    p = msg.get('payload', {})
    if 'label' in p:
        print(f"[{p['label']}] {p['addr']}  {p['ctx']}")
    elif 'msg' in p:
        print(f"* {p['msg']}")

dev = frida.get_local_device()
pid = dev.spawn([EXE, ARG], cwd=CWD)
print(f"spawned pid={pid}")
session = dev.attach(pid)
script = session.create_script(SCRIPT)
script.on('message', on_message)
script.load()
dev.resume(pid)
print("resumed, waiting 50s...")
time.sleep(50)
try:
    session.detach()
except Exception:
    pass
print("done")
