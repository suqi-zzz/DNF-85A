"""Observe verified 85A lobby function entries; never input or rewrite state."""
import argparse
import json
from pathlib import Path
import sys
import time

sys.path.insert(0, r'D:\devtools\python-frida')
import frida

SCRIPT = r'''
let role = null, previous = '';
function state() {
  if (role === null) return {};
  try {
    return {object:role.toString(), ready:role.add(0x3c).readU8(),
      pending:role.add(0x6c).readU8(), scene:ptr('0x1e9bbb4').readS32(),
      regionFlag:ptr('0x1e72a01').readU8(),
      channelButton:role.add(0x180).readPointer().toString(),
      roleCount:(role.add(0x48).readPointer().sub(role.add(0x44).readPointer()).toInt32()/4)};
  } catch(e) { return {readError:String(e)}; }
}
// Current 85A DNF.exe 0x138D910 polls the role screen's button objects.
Interceptor.attach(ptr('0x138d910'), {
  onEnter() {
    role=this.context.ecx;
    const s=state(), encoded=JSON.stringify(s);
    if(encoded!==previous){previous=encoded;send({event:'lobby-state',...s});}
  }
});
// Function entry, not an instruction in the middle of an ACK dispatcher.
Interceptor.attach(ptr('0x14502a0'), {
  onEnter() {this.channel=this.returnAddress.equals(ptr('0x138d97f'));},
  onLeave(value) {
    if(this.channel && (value.toUInt32()&255)!==0)
      send({event:'channel-button-click',...state()});
  }
});
Interceptor.attach(ptr('0x555e80'), {
  onEnter(args) {
    send({event:'scene-request',target:args[0].toInt32(),value:args[1].toInt32(),
      caller:this.returnAddress.toString(),...state()});
  }
});
Interceptor.attach(ptr('0x13c78b0'), {
  onEnter(args) {
    const opcode=args[0].toUInt32();
    if(opcode===3||opcode===4||opcode===5)
      send({event:'command-built',opcode,caller:this.returnAddress.toString()});
  }
});
send({ready:true,pid:Process.id,policy:'observation-only'});
'''


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('pid', type=int)
    parser.add_argument('--seconds', type=int, default=180)
    parser.add_argument('--out', required=True)
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    session = frida.attach(args.pid)
    with Path(args.out).open('w', encoding='utf-8') as output:
        def receive(message, data):
            record = {'time': time.time(), 'message': message}
            output.write(json.dumps(record, ensure_ascii=False) + '\n')
            output.flush()
            print(json.dumps(message, ensure_ascii=False), flush=True)
        script = session.create_script(SCRIPT)
        script.on('message', receive)
        script.load()
        try:
            time.sleep(args.seconds)
        finally:
            try:
                session.detach()
            except frida.InvalidOperationError:
                pass


if __name__ == '__main__':
    main()
