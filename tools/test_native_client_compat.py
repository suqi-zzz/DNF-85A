"""Exercise the real Frida callbacks offline; does not attach to any process."""
import ast
from pathlib import Path
import subprocess
import sys


HARNESS = r'''
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const source=fs.readFileSync(0,'utf8');
const bytes=new Map(), hooks=new Map(), events=[];
class Pointer {
  constructor(value){this.value=Number(value)>>>0;}
  add(value){return ptr(this.value+Number(value));}
  sub(value){return ptr(this.value-ptr(value).value);}
  toUInt32(){return this.value;}
  toInt32(){return this.value|0;}
  toString(){return '0x'+this.value.toString(16);}
  isNull(){return this.value===0;}
  readU8(){assert(bytes.has(this.value),'unexpected read at '+this);return bytes.get(this.value);}
  readU16(){return this.readU8()|(this.add(1).readU8()<<8);}
  readU32(){return (this.readU16()|(this.add(2).readU16()<<16))>>>0;}
  readPointer(){return ptr(this.readU32());}
  readByteArray(length){return Uint8Array.from({length},(_,i)=>this.add(i).readU8()).buffer;}
  readUtf16String(){return '1?127.0.0.1?7001?offline';}
}
function ptr(value){return value instanceof Pointer?value:new Pointer(value);}
function write(address,value,size=4){for(let i=0;i<size;i++)bytes.set(address+i,(value>>>(i*8))&255);}
// Byte signatures captured from the current 85A IDA database.
for(const [address,hex] of Object.entries({
  '0x13de5c0':'558bec8b490c8b018b40405dffe0',
  '0x93e660':'558bec6aff68d3ef7701',
  '0x55e2f0':'558bec6aff68f02e7401',
  '0x1388450':'c6416c00c20400',
  '0x5ac950':'558bec83ec188d45ff6a0150',
  '0xb56180':'558beca184c5e90183ec1c57',
  '0x9c4680':'558bec6aff68b06f7801',
  '0x13c78b0':'558bec6aff6820a88101',
  '0x581a10':'558bec83ec088d45f850',
  '0x26531f3':'683471a2e7515253',
  '0xb121b0':'558bec8b4d1083ec24',
  '0x1330e30':'558bec51538a5d08',
  '0x6cc8b0':'558bec81c1c00a0000',
  '0xabe980':'558bec83ec245356578d790c',
  '0x1378864':'d1e883c00f8d4dd08945e8'
})){Array.from(Buffer.from(hex,'hex')).forEach((value,i)=>write(Number(address)+i,value,1));}
function NativeFunction(){return ()=>ptr(0x9000);}
vm.runInNewContext(source,{ptr,NativeFunction,Uint8Array,send:event=>events.push(event),
  Process:{arch:'ia32',id:123,getModuleByName:name=>({base:ptr(0x400000),getExportByName:()=>ptr(0x9000)})},
  Interceptor:{attach:(address,callbacks)=>hooks.set(address.toUInt32(),callbacks)}});
function enter(address,args=[],extra={}){const call={threadId:7,...extra};hooks.get(address).onEnter.call(call,args.map(ptr));return call;}
function leave(address,call,result=0){const value={value:result,toInt32(){return this.value;},replace(next){this.value=next;}};
  const callback=hooks.get(address).onLeave;if(callback)callback.call(call,value);return value.value;}
function frame(packetClass,id){write(0x8000,packetClass,1);write(0x8001,id,2);return enter(0x93e660,[0x8000]);}
function gate(id){const call=enter(0x13de5c0,[id]);return leave(0x13de5c0,call);}
// The formerly omitted notifications must reach the original consumers.
for(const id of [3,22,24,31,36,115,348,487]){const call=frame(0,id);assert.equal(gate(id),1);leave(0x93e660,call);}
for(const id of [4,7,18,19,31,32,33,34,48,143]){const call=frame(1,id);assert.equal(gate(id),1);leave(0x93e660,call);}
// A command with the same numeric id, an unknown notification, and a
// mismatched inner id retain the original decision.
for(const [cls,id,inner] of [[1,3,3],[0,999,999],[0,3,38]]){
  const call=frame(cls,id);assert.equal(gate(inner),0);leave(0x93e660,call);
}
const outer=frame(0,3),inner=frame(0,999);assert.equal(gate(999),0);
leave(0x93e660,inner);assert.equal(gate(3),1);leave(0x93e660,outer);
assert.equal(gate(3),0,'a completed frame must not authorize a later call');
// Model a native reader writing its UID-resolved object. The observer must
// report the real before/after values, and a failed lookup must stay null.
write(0xa030,0);
const reader=enter(0x5ac950),lookup=enter(0xb56180,[41]);
hooks.get(0xb56180).onLeave.call(lookup,ptr(0xa000));
write(0xa030,1);hooks.get(0x5ac950).onLeave.call(reader);
assert.deepEqual(JSON.parse(JSON.stringify(events.find(event=>event.event==='user-state-reader-returned').members.map(x=>[x.uid,x.before,x.after]))),[[41,0,1]]);
const missingReader=enter(0x5ac950),missingLookup=enter(0xb56180,[99]);
hooks.get(0xb56180).onLeave.call(missingLookup,ptr(0));hooks.get(0x5ac950).onLeave.call(missingReader);
assert.equal(events.at(-1).members[0].after,null);
// The right direction is the stack argument 1, even when EBX is 4.
write(0xb000+1600,1,1);write(0xb000+1868,0,1);write(0xb000+1756,0,1);
write(0x1e9c584,0xc000);write(0xc000+84,0xa000);
const before=new Map(bytes);
const move=enter(0x9c4680,[1,0,0xd000,0xd004],{context:{ecx:ptr(0xb000),ebx:ptr(4)}});
const decision=events.find(event=>event.event==='tutorial-gate-decision');
assert.equal(decision.direction,1);assert.equal(decision.ordinaryDirectionEnabled,true);
assert.equal(decision.specialGateEnabled,0);assert.equal(decision.playerState,1);
enter(0x13c78b0,[45]);leave(0x9c4680,move);
assert.equal(events.filter(event=>event.event==='tutorial-move-command-built').length,1);
enter(0x13c78b0,[45]);
assert.equal(events.filter(event=>event.event==='tutorial-move-command-built').length,1);
assert.deepEqual(bytes,before,'observation callbacks must not write client state');
// A pause TX is insufficient: observe the original reader and every actor
// consumer as well as the native timer, retaining nested call ownership.
write(0x1f706f0,0xe000);write(0xe000,41,2);write(0xe002,0,1);write(0xe003,1,1);
write(0xb04c,0xc000);write(0xb088,0xc100);write(0xa384,0);
const pauseBefore=new Map(bytes),pauseReader=enter(0x581a10);
const pause=enter(0x26531f3,[1],{context:{ecx:ptr(0xb000)},returnAddress:ptr(0x581a73)});
enter(0xb121b0,[1,0xc000,0xc100]);
write(0xc110,0xd000);write(0xc114,0xd008);write(0xd000,0xa000);write(0xd004,0xa100);write(0x1f0cd30,0xa000);
const activePauseBefore=new Map(bytes);
enter(0xabe980,[1],{context:{ecx:ptr(0xc100)}});
const actor=enter(0x1330e30,[1],{context:{ecx:ptr(0xa000)}});
// Only the modeled native actor function writes its freeze bit.
write(0xa384,4);leave(0x1330e30,actor);
enter(0x6cc8b0,[1],{context:{ecx:ptr(0xc000)}});
leave(0x26531f3,pause);leave(0x581a10,pauseReader);
const paused=events.find(event=>event.event==='native-scene-pause-returned');
assert.equal(paused.paused,1);assert.equal(paused.animations,1);assert.equal(paused.mismatches,0);
assert.equal(paused.owner.activeObjects,'0xc100');assert.equal(paused.timerCalls[0].paused,1);
assert.equal(paused.activeActorOwner.count,2);assert.equal(paused.activeActorOwner.includesLocalPlayer,true);
assert.equal(events.at(-1).pauseCalls,1);assert.equal(events.at(-1).fields.uid,41);
write(0xa384,0);assert.deepEqual(bytes,activePauseBefore,'pause observers must not mutate state');
// The marker branch changes a temporary width value; it preserves the
// actor and all memory. Native SHR/ADD must then match the right anchor.
const markerBefore=new Map(bytes),markerContext={eax:ptr(156),ecx:ptr(0xa000)};
enter(0x1378864,[],{context:markerContext});
assert.equal((markerContext.eax.toUInt32()>>>1)+15,15);
assert.equal(markerContext.ecx.toUInt32(),0xa000);assert.deepEqual(bytes,markerBefore);
console.log('PASS notification admission, frame isolation, native state observations, right-gate direction, CMD45 scope');
'''


def main():
    path = Path(__file__).with_name('native_client_compat.py')
    tree = ast.parse(path.read_text(encoding='utf-8'))
    script = next(ast.literal_eval(node.value) for node in tree.body
                  if isinstance(node, ast.Assign)
                  and any(isinstance(target, ast.Name) and target.id == 'SCRIPT'
                          for target in node.targets))
    result = subprocess.run(['node', '-e', HARNESS], input=script, text=True)
    return result.returncode


if __name__ == '__main__':
    sys.exit(main())
