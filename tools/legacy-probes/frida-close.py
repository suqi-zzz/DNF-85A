import frida, sys, time

JS = r'''
var mod = Module.findBaseAddress('ws2_32.dll');
console.log('ws2_32 base: ' + mod);

var closeFn = Module.getExportByName('ws2_32.dll', 'closesocket');
console.log('closesocket: ' + closeFn);
Interceptor.attach(closeFn, {
    onEnter: function (args) {
        var sock = args[0].toInt32();
        console.log('=== closesocket sock=' + sock + ' tid=' + Process.getCurrentThreadId());
        var bt = Thread.backtrace(this.context, Backtracer.ACCURATE);
        console.log(bt.map(function (a) { return '  ' + a + ' ' + DebugSymbol.fromAddress(a); }).join('\n'));
    }
});

var sendFn = Module.getExportByName('ws2_32.dll', 'send');
Interceptor.attach(sendFn, {
    onEnter: function (args) {
        var len = args[2].toInt32();
        var buf = Memory.readByteArray(args[1], Math.min(len, 64));
        console.log('=== send sock=' + args[0].toInt32() + ' len=' + len + ' first64=' + Array.from(new Uint8Array(buf)).map(b => b.toString(16).padStart(2,'0')).join(' '));
    }
});

var recvFn = Module.getExportByName('ws2_32.dll', 'recv');
Interceptor.attach(recvFn, {
    onEnter: function (args) { this.buf = args[1]; },
    onLeave: function (retval) {
        var n = retval.toInt32();
        if (n > 0) {
            var buf = Memory.readByteArray(this.buf, Math.min(n, 64));
            console.log('=== recv n=' + n + ' first64=' + Array.from(new Uint8Array(buf)).map(b => b.toString(16).padStart(2,'0')).join(' '));
        }
    }
});

console.log('hooks installed');
'''

def on_message(msg, data):
    if msg['type'] == 'send':
        print(msg['payload'], flush=True)
    else:
        print('[ERR]', msg, flush=True)

pid = int(sys.argv[1])
print('attaching to', pid, flush=True)
session = frida.attach(pid)
script = session.create_script(JS)
script.on('message', on_message)
script.load()
print('attached, waiting 25s ...', flush=True)
time.sleep(25)
session.detach()
print('detached', flush=True)
