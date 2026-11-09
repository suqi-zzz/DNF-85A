import frida, sys, time
EXE = r"D:\网单\DNF\85A\DNF\Run\DNF.exe"
ARG = "1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030"
CWD = r"D:\网单\DNF\85A\DNF\Run"
dev = frida.get_local_device()
pid = dev.spawn([EXE, ARG], cwd=CWD)
sess = frida.attach(pid)
src = """
setImmediate(function() {
  send({t:'ready'});
});
"""
script = sess.create_script(src)
script.load()
dev.resume(pid)
time.sleep(22)
ranges = Process.enumerateRanges('r--')
target = null
for r in ranges:
    if r.base.compare(ptr('0x1f300000')) >= 0 and r.base.compare(ptr('0x1f600000')) < 0:
        target = r
        break
if target is null:
    print("range not found")
else:
    addr = target.base
    size = min(target.size, 0x40000)
    try:
        data = addr.read(size)
        s = data.hex()
        # 找 [cain]
        needle = "5b6361696e5d"  # "[cain]"
        idx = s.find(needle)
        print("base=", addr, "size=", target.size, "[cain] idx=", idx)
        if idx >= 0:
            start = max(0, idx - 200)
            chunk = data[start:start+600]
            print(repr(bytes(chunk)))
    except Exception as e:
        print("read err", e)
dev.kill(pid)
