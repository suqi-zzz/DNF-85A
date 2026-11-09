import frida, sys, time

EXE = r'D:\网单\DNF\85A\DNF\Run\DNF.exe'
CWD = r'D:\网单\DNF\85A\DNF\Run'
ARG = r'1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030'

SCRIPT = r'''
setTimeout(function() {
    var pat = '63 68 61 6e 6e 65 6c 5f 69 6e 66 6f';  // "channel_info"
    var ranges = Process.enumerateRanges('r--');
    var seen = 0;
    var out = [];
    for (var i = 0; i < ranges.length && seen < 12; i++) {
        var r = ranges[i];
        if (r.size > 256 * 1024 * 1024) continue;
        try {
            var m = Memory.scanSync(r.base, r.size, pat);
            for (var j = 0; j < m.length && seen < 12; j++) {
                var addr = m[j].address;
                var buf = null;
                try { buf = addr.readByteArray(96); } catch (e) {}
                if (buf === null) { continue; }
                var arr = new Uint8Array(buf);
                var s = '';
                for (var k = 0; k < arr.length; k++) {
                    var b = arr[k];
                    s += (b >= 32 && b < 127) ? String.fromCharCode(b) : '.';
                }
                send({addr: addr.toString(), s: s});
                seen++;
            }
        } catch (e) {}
    }
    send({msg: 'scan done, hits=' + seen});
}, 20000);
'''

def on_message(msg, data):
    p = msg.get('payload', {})
    if 'addr' in p:
        print(f"{p['addr']}  {p['s']}")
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
