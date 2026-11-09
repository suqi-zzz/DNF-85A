import frida, sys, time

EXE = r'D:\网单\DNF\85A\DNF\Run\DNF.exe'
CWD = r'D:\网单\DNF\85A\DNF\Run'
ARG = r'1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030'

SCRIPT = r'''
setTimeout(function() {
    var pat = '63 68 61 6e 6e 65 6c 5f 69 6e 66 6f 5f 64 6e 61 6d 65 5f 34';  // "channel_info_dname_4"
    var ranges = Process.enumerateRanges('r--');
    for (var i = 0; i < ranges.length; i++) {
        var r = ranges[i];
        if (r.size > 256 * 1024 * 1024) continue;
        try {
            var m = Memory.scanSync(r.base, r.size, pat);
            if (m.length > 0) {
                var base = m[0].address;
                send({msg: 'found at ' + base.toString()});
                for (var off = 0; off < 16384; off += 512) {
                    var buf = null;
                    try { buf = base.add(off).readByteArray(512); } catch (e) { continue; }
                    if (buf === null) continue;
                    var arr = new Uint8Array(buf);
                    var s = '';
                    for (var k = 0; k < arr.length; k++) {
                        var b = arr[k];
                        s += (b >= 32 && b < 127) ? String.fromCharCode(b) : '.';
                    }
                    send({off: off, s: s});
                }
                return;
            }
        } catch (e) {}
    }
    send({msg: 'not found'});
}, 20000);
'''

def on_message(msg, data):
    p = msg.get('payload', {})
    if 'off' in p:
        print(f"[{p['off']:05d}] {p['s']}")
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
print("resumed, waiting 45s...")
time.sleep(45)
try:
    session.detach()
except Exception:
    pass
print("done")
