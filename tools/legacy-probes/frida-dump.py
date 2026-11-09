import frida, sys, time

JS = r'''
console.log('pid=' + Process.id);

var ws = Process.getModuleByName('ws2_32.dll');
var state = { expect: 0, got: 0, msg: 0 };

function hook(name, cb) {
    try { Interceptor.attach(ws.getExportByName(name), cb); } catch (e) { console.log('hook ' + name + ' fail ' + e); }
}

hook('recv', {
    onEnter: function (args) { this.buf = args[1]; },
    onLeave: function (retval) {
        var n = retval.toInt32();
        if (n <= 0) return;
        var p = this.buf;
        if (n === 11) {
            var msg = p.add(1).readU8();
            var len = p.add(2).readU32();
            state.msg = msg; state.expect = len - 11; state.got = 0;
            if (state.expect === 0) schedule();
            return;
        }
        state.got += n;
        if (state.got >= state.expect) schedule();
    }
});

var done = false;
function schedule() {
    if (state.msg !== 3 || done) return;
    done = true;
    setTimeout(function () {
        console.log('--- dump channel records ---');
        var ranges = Process.enumerateRanges('rw-');
        var found = 0;
        for (var i = 0; i < ranges.length && found < 3; i++) {
            var r = ranges[i];
            if (r.size > 256 * 1024 * 1024) continue;
            try {
                var res = Memory.scanSync(r.base, r.size, '63 68 2e 31 31');  // ch.11
                for (var j = 0; j < res.length && found < 3; j++) {
                    var a = res[j].address;
                    found++;
                    console.log('=== hit ' + a + ' ===');
                    try {
                        console.log(hexdump(a.sub(32), { length: 160, ansi: false }));
                    } catch (e) { console.log('dump fail ' + e); }
                }
            } catch (e) {}
        }
        console.log('hits dumped: ' + found);
    }, 1000);
}
'''

def on_message(msg, data):
    if msg['type'] == 'send':
        print(msg['payload'], flush=True)
    else:
        print('[ERR]', msg, flush=True)

exe = r'D:\网单\DNF\85A\DNF\Run\DNF.exe'
cwd = r'D:\网单\DNF\85A\DNF\Run'
arg = '1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030'

pid = frida.spawn([exe, arg], cwd=cwd)
print('spawned', pid, flush=True)
session = frida.attach(pid)
script = session.create_script(JS)
script.on('message', on_message)
script.load()
frida.resume(pid)
time.sleep(16)
try: session.detach()
except Exception as e: print('detach', e, flush=True)
print('done', flush=True)
