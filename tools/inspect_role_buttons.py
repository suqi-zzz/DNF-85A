"""Observe incoming ACK dispatch in the user's existing test client only."""
import argparse
import json
from pathlib import Path
import sys
import time

sys.path.insert(0,r'D:\devtools\python-frida')
import frida

SCRIPT=r'''
const state=ptr('0x1f41d0c').readPointer();
send({ready:true,pid:Process.id,packetSuppressed:state.add(0x36b29d).readU8()});
Interceptor.attach(ptr('0x93c2b0'), {
  onEnter(args){
    const p=args[0];const id=p.add(1).readU16();
    if(id===3)send({event:'ack-entry',id,status:args[1].toUInt32(),error:args[2].toUInt32()});
  }
});
Interceptor.attach(ptr('0x93c385'), {
  onEnter(){
    const c=this.context;
    if(c.esi.toUInt32()===3)send({event:'ack-callback',id:3,
      function:c.eax.readPointer().toString(),
      status:c.ebp.add(12).readU32(),error:c.ebp.add(16).readU32()});
  }
});
Interceptor.attach(ptr('0x1388d80'),{
  onEnter(args){send({event:'slot-capacity',limit:args[0].toUInt32(),delta:args[1].toUInt32()});}
});
'''

def main():
    p=argparse.ArgumentParser()
    p.add_argument('pid',type=int)
    p.add_argument('--seconds',type=int,default=90)
    p.add_argument('--out',required=True)
    a=p.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    session=frida.attach(a.pid)
    with Path(a.out).open('w',encoding='utf-8') as output:
        def receive(message,data):
            record={'time':time.time(),'message':message}
            output.write(json.dumps(record,ensure_ascii=False)+'\n');output.flush()
            print(json.dumps(message,ensure_ascii=False),flush=True)
        script=session.create_script(SCRIPT)
        script.on('message',receive)
        script.load()
        try:time.sleep(a.seconds)
        finally:
            try:session.detach()
            except frida.InvalidOperationError:pass

if __name__=='__main__':main()
