import frida, sys, time

EXE = r'D:\网单\DNF\85A\DNF\Run\DNF.exe'
CWD = r'D:\网单\DNF\85A\DNF\Run'
ARG = r'1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030'

SCRIPT = r'''
var found = [];
function scan(pattern, label) {
    var ranges = Process.enumerateRanges('r--');
    var hits = 0;
    for (var i = 0; i < ranges.length && hits < 40; i++) {
        var r = ranges[i];
        if (r.size > 256 * 1024 * 1024) continue;
        try {
            var m = Memory.scanSync(r.base, r.size, pattern);
            for (var j = 0; j < m.length && hits < 40; j++) {
                var addr = m[j].address;
                var ctx = '';
                try { ctx = addr.readUtf8String(64); } catch (e) { ctx = '<read fail>'; }
                send({label: label, addr: addr.toString(), ctx: ctx});
                hits++;
            }
        } catch (e) {}
    }
    send({done: label, hits: hits});
}

setTimeout(function() {
    send({msg: 'start scan'});
    scan('63 68 61 6e 6e 65 6c 5f 69 6e 66 6f', 'channel_info-ascii');
    scan('63 68 6e 5f 63 68 61 6e 6e 65 6c', 'chn_channel-ascii');
    scan('63 68 61 6e 6e 65 6c 5f 69 6e 66 6f 5f 63 6e 61 6d 65', 'cname-ascii');
    send({msg: 'scan complete'});
}, 20000);
'''

def on_message(msg, data):
    p = msg.get('payload', {})
    if 'label' in p and p['label'] in ('channel_info-ascii',):
        print(f"[{p['label']}] {p['addr']}: {p['ctx']}")
    elif 'done' in p:
        print(f"--- {p['done']}: {p['hits']} hits")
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
print("resumed, waiting 60s...")
time.sleep(60)
try:
    session.detach()
except Exception:
    pass
print("done")
