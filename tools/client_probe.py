"""Read-only Frida inspection of the explicitly selected 85A client PID."""
import argparse
import json
import sys

sys.path.insert(0, r'D:\devtools\python-frida')
import frida

JS = r'''
rpc.exports = {
  info() {
    return {pid: Process.id, arch: Process.arch, module: Process.getModuleByName('DNF.exe'),
      ranges: Process.enumerateRanges('r--').map(r => ({base:r.base.toString(),size:r.size}))};
  },
  read(address, length) {
    return Array.from(new Uint8Array(ptr(address).readByteArray(length)));
  },
  binary(address, length) { return ptr(address).readByteArray(length); },
  module() {
    const m=Process.getModuleByName('DNF.exe');
    return {base:m.base.toString(),size:m.size,ranges:m.enumerateRanges('r--').map(r=>({base:r.base.toString(),size:r.size}))};
  },
  scan(pattern, protection, limit, context) {
    let hits = [];
    for (const r of Process.enumerateRanges(protection)) {
      for (let off=0; off<r.size && hits.length<limit; off+=0x200000) {
        const size=Math.min(r.size-off,0x200000);
        let found=[];
        try {found=Memory.scanSync(r.base.add(off),size,pattern);} catch(e) {continue;}
        for(const m of found) {
          let bytes=[];
          try {bytes=Array.from(new Uint8Array(m.address.readByteArray(context)));}catch(e){}
          hits.push({address:m.address.toString(),range:r.base.toString(),size:r.size,bytes});
          if(hits.length>=limit)break;
        }
      }
      if(hits.length>=limit)break;
    }
    return hits;
  }
};
'''

def main():
    p=argparse.ArgumentParser()
    p.add_argument('pid',type=int)
    p.add_argument('operation',choices=['info','scan','read','dump-module'])
    p.add_argument('value',nargs='?',default='')
    p.add_argument('--protection',default='r--')
    p.add_argument('--limit',type=int,default=8)
    p.add_argument('--length',type=int,default=512)
    a=p.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    session=frida.attach(a.pid)
    try:
        script=session.create_script(JS)
        script.load()
        api=script.exports_sync
        if a.operation=='info':result=api.info()
        elif a.operation=='read':result=api.read(a.value,a.length)
        elif a.operation=='dump-module':
            from pathlib import Path
            m=api.module()
            base=int(m['base'],16)
            total=0
            with Path(a.value).open('wb') as f:
                f.truncate(m['size'])
                for r in m['ranges']:
                    start=int(r['base'],16)
                    f.seek(start-base)
                    data=api.binary(r['base'],r['size'])
                    f.write(data)
                    total+=len(data)
            result={'out':a.value,'read_bytes':total,'module':m}
        else:
            pattern=' '.join(f'{v:02x}' for v in a.value.encode('ascii'))
            result=api.scan(pattern,a.protection,a.limit,a.length)
            for hit in result:
                b=bytes(hit.pop('bytes'))
                hit['ascii']=''.join(chr(x) if 32<=x<127 else '.' for x in b)
                hit['hex']=b.hex()
        print(json.dumps(result,ensure_ascii=False))
    finally:
        session.detach()

if __name__=='__main__':main()
