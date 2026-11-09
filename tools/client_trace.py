"""Observe an explicitly selected local client; no packet or memory rewriting."""
import argparse
import json
from pathlib import Path
import sys
import time

sys.path.insert(0,r'D:\devtools\python-frida')
import frida

JS=r'''
function hex(p,n) {
  try{return Array.from(new Uint8Array(p.readByteArray(Math.min(n,96)))).map(v=>v.toString(16).padStart(2,'0')).join('');}
  catch(e){return '';}
}
const ws=Process.getModuleByName('ws2_32.dll');
Process.setExceptionHandler(function(d) {
  send({exception:d.type,address:d.address.toString(),memory:d.memory,
    stack:Thread.backtrace(d.context,Backtracer.FUZZY).map(a=>a.toString())});
  return false;
});
for(const name of ['send','recv']) {
  Interceptor.attach(ws.getExportByName(name),{
    onEnter(args){
      this.buf=args[1];this.length=args[2].toInt32();this.sock=args[0].toUInt32();
      this.stack=Thread.backtrace(this.context,Backtracer.ACCURATE).map(a=>a.toString());
      this.ret=this.returnAddress.toString();
      if(name==='send')send({api:name,socket:this.sock,length:this.length,hex:hex(this.buf,this.length),ret:this.ret,stack:this.stack});
    },
    onLeave(rv){if(name==='recv'&&rv.toInt32()>0)send({api:name,socket:this.sock,length:rv.toInt32(),hex:hex(this.buf,rv.toInt32()),ret:this.ret,stack:this.stack});}
  });
}
send({ready:true,pid:Process.id});
// Addresses below come from the current 85A DNF.exe disassembly captured in
// _tmp/DNF-memory.bin; they observe the channel model without changing it.
Interceptor.attach(ptr('0x51f050'), {
  onEnter(args){this.name=args[0].readCString();},
  onLeave(rv){send({model:'server-group',name:this.name,value:rv.toInt32()});}
});
Interceptor.attach(ptr('0x45fe10'), {
  onEnter(args){const p=args[0];send({model:'add-channel',group:p.readU32(),channel:p.add(4).readU32()});}
});
Interceptor.attach(ptr('0x1540030'), {
  onEnter(args){this.key=args[0].toUInt32();this.caller=this.returnAddress.toString();},
  onLeave(rv){if(this.caller==='0x45fe54')send({model:'script-lookup',key:this.key,result:rv.toString()});}
});
'''

def main():
    p=argparse.ArgumentParser()
    p.add_argument('pid',type=int)
    p.add_argument('--out',required=True)
    p.add_argument('--seconds',type=int,default=60)
    a=p.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    s=frida.attach(a.pid)
    with Path(a.out).open('w',encoding='utf-8') as f:
        def message(msg,data):
            value={'time':time.time(),'message':msg}
            f.write(json.dumps(value,ensure_ascii=False)+'\n');f.flush()
            print(json.dumps(msg,ensure_ascii=False),flush=True)
        q=s.create_script(JS)
        q.on('message',message)
        q.load()
        try:time.sleep(a.seconds)
        finally:s.detach()

if __name__=='__main__':main()
