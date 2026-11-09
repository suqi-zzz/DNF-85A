import frida, sys, time

EXE = r'D:\网单\DNF\85A\DNF\Run\DNF.exe'
CWD = r'D:\网单\DNF\85A\DNF\Run'
ARG = r'1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030'

SCRIPT = r'''
setTimeout(function() {
    var pat = '5b 63 61 69 6e 5d 2e 5b 2f 63 61 69 6e 5d';  // "[cain].[/cain]"
    var ranges = Process.enumerateRanges('r--');
    var found = null;
    for (var i = 0; i < ranges.length && !found; i++) {
        var r = ranges[i];
        try {
            var m = Memory.scanSync(r.base, r.size, pat);
            if (m.length > 0) { found = m[0].address; }
        } catch (e) {}
    }
    if (!found) { send({msg: 'not found'}); return; }
    send({msg: 'found at ' + found.toString()});
    var base = found.add(-128);
    for (var off = 0; off < 4096; off += 512) {
        var buf = null;
        try { buf = base.add(off).readByteArray(512); } catch (e) { continue; }
        if (!buf) continue;
        var a = new Uint8Array(buf);
        var s = '';
        for (var k = 0; k < a.length; k++) { var b = a[k]; s += (b >= 32 && b < 127) ? String.fromCharCode(b) : '.'; }
        send({off: off - 128, s: s});
    }
}, 22000);
'''

def on_message(msg, data):
    p = msg.get('payload', {})
    if 'off' in p:
        print(f"[{p['off']:06d}] {p['s']}")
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
