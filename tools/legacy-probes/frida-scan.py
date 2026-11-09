import frida, sys, time

JS = r'''
console.log('pid=' + Process.id + ' arch=' + Process.arch);

var ws = Process.getModuleByName('ws2_32.dll');
var state = { sock: 0, buf: [], expect: 0, got: 0, msg: 0 };

function scanFor(needle) {
    var hits = [];
    var ranges = Process.enumerateRanges('rw-');
    for (var i = 0; i < ranges.length; i++) {
        var r = ranges[i];
        if (r.size > 256 * 1024 * 1024) continue;
        try {
            var res = Memory.scanSync(r.base, r.size, needle);
            for (var j = 0; j < res.length && hits.length < 20; j++) {
                hits.push(res[j].address.toString());
            }
        } catch (e) {}
    }
    return hits;
}

function hook(name, cb) {
    try {
        var fn = ws.getExportByName(name);
        Interceptor.attach(fn, cb);
    } catch (e) { console.log('hook ' + name + ' failed: ' + e); }
}

hook('send', {
    onEnter: function (args) {
        var len = args[2].toInt32();
        if (len === 11) {
            var p = args[1];
            var b = [p.add(0).readU8(), p.add(1).readU8()];
            console.log('SEND msg=0x' + b[1].toString(16));
            state.msg = b[1];
        }
    }
});

hook('recv', {
    onEnter: function (args) { this.buf = args[1]; this.sock = args[0].toInt32(); },
    onLeave: function (retval) {
        var n = retval.toInt32();
        if (n <= 0) return;
        var p = this.buf;
        if (n === 11) {
            var cls = p.readU8();
            var msg = p.add(1).readU8();
            var len = p.add(2).readU32();
            console.log('RECV hdr cls=0x' + cls.toString(16) + ' msg=0x' + msg.toString(16) + ' len=' + len);
            state.expect = len - 11;
            state.got = 0;
            state.msg = msg;
            state.buf = [];
            if (state.expect === 0) {
                scheduleScan(msg);
            }
            return;
        }
        state.got += n;
        if (state.got >= state.expect) {
            console.log('RECV body complete msg=0x' + state.msg.toString(16) + ' bytes=' + state.got);
            scheduleScan(state.msg);
        }
    }
});

var scanned = false;
function scheduleScan(msg) {
    if (msg !== 3 || scanned) return;
    scanned = true;
    setTimeout(function () {
        console.log('--- scanning memory for channel names ---');
        var h1 = scanFor('63 68 2e 31 31');   // "ch.11"
        var h2 = scanFor('63 61 69 6e');      // "cain"
        console.log('"ch.11" hits: ' + JSON.stringify(h1));
        console.log('"cain" hits: ' + JSON.stringify(h2));
    }, 800);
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
print('resumed', flush=True)
time.sleep(18)
try: session.detach()
except Exception as e: print('detach', e, flush=True)
print('done', flush=True)
