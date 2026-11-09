import frida, sys, time

JS = r'''
console.log('pid=' + Process.id);
var ws = Process.getModuleByName('ws2_32.dll');
var state = { msg: 0, expect: 0, got: 0 };
Interceptor.attach(ws.getExportByName('recv'), {
    onEnter: function (args) { this.buf = args[1]; },
    onLeave: function (retval) {
        var n = retval.toInt32();
        if (n <= 0) return;
        var p = this.buf;
        if (n === 11) {
            state.msg = p.add(1).readU8();
            state.expect = p.add(2).readU32() - 11;
            state.got = 0;
            if (state.expect <= 0) go();
            return;
        }
        state.got += n;
        if (state.got >= state.expect) go();
    }
});

var done = false;
function go() {
    if (state.msg !== 3 || done) return;
    done = true;
    setTimeout(function () {
        console.log('--- scan group records ---');
        var ranges = Process.enumerateRanges('rw-');
        var n = 0;
        for (var i = 0; i < ranges.length && n < 6; i++) {
            var r = ranges[i];
            if (r.size > 256 * 1024 * 1024) continue;
            try {
                var res = Memory.scanSync(r.base, r.size, '63 61 69 6e 00');
                for (var j = 0; j < res.length && n < 6; j++) {
                    var a = res[j].address;
                    n++;
                    console.log('=== cain @ ' + a + ' ===');
                    try { console.log(hexdump(a, { length: 96, ansi: false })); } catch (e) {}
                }
            } catch (e) {}
        }
        console.log('scanned ' + n);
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
time.sleep(14)
try: session.detach()
except Exception as e: pass
print('done', flush=True)
