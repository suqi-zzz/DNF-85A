import frida, sys, time

JS = r'''
console.log('pid=' + Process.id + ' arch=' + Process.arch);

function fmtBacktrace(ctx) {
    var bt = Thread.backtrace(ctx, Backtracer.ACCURATE);
    var out = [];
    for (var i = 0; i < bt.length; i++) {
        var a = bt[i];
        var sym = '';
        try { sym = DebugSymbol.fromAddress(a).toString(); } catch (e) { sym = '?'; }
        out.push('  #' + i + ' ' + a + ' ' + sym);
    }
    return out.join('\n');
}

var ws = Process.getModuleByName('ws2_32.dll');
console.log('ws2_32 base=' + ws.base);

function hook(name, cb) {
    try {
        var fn = ws.getExportByName(name);
        Interceptor.attach(fn, cb);
        console.log('hooked ' + name + ' @ ' + fn);
    } catch (e) { console.log('hook ' + name + ' failed: ' + e); }
}

hook('closesocket', {
    onEnter: function (args) {
        console.log('=== closesocket sock=' + args[0].toInt32());
        console.log(fmtBacktrace(this.context));
    }
});

hook('send', {
    onEnter: function (args) {
        var len = args[2].toInt32();
        if (len > 0 && len < 8192) {
            console.log('SEND sock=' + args[0].toInt32() + ' len=' + len);
            try { console.log(hexdump(args[1], { length: Math.min(len, 32), ansi: false })); } catch (e) {}
        }
    }
});

hook('recv', {
    onEnter: function (args) { this.buf = args[1]; this.sock = args[0].toInt32(); },
    onLeave: function (retval) {
        var n = retval.toInt32();
        if (n > 0) {
            console.log('RECV sock=' + this.sock + ' n=' + n);
            try { console.log(hexdump(this.buf, { length: Math.min(n, 32), ansi: false })); } catch (e) {}
        } else {
            console.log('RECV sock=' + this.sock + ' ret=' + n);
        }
    }
});

console.log('hooks done');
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
time.sleep(15)
try: session.detach()
except Exception as e: print('detach', e, flush=True)
print('done', flush=True)
