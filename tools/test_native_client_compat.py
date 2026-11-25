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
const bytes=new Map(), hooks=new Map(), events=[], attachmentOrder=[];
class Pointer {
  constructor(value){this.value=Number(value)>>>0;}
  add(value){return ptr(this.value+Number(value));}
  sub(value){return ptr(this.value-ptr(value).value);}
  toUInt32(){return this.value;}
  toInt32(){return this.value|0;}
  equals(other){return this.value===ptr(other).value;}
  toString(){return '0x'+this.value.toString(16);}
  isNull(){return this.value===0;}
  readU8(){assert(bytes.has(this.value),'unexpected read at '+this);return bytes.get(this.value);}
  readU16(){return this.readU8()|(this.add(1).readU8()<<8);}
  readU32(){return (this.readU16()|(this.add(2).readU16()<<16))>>>0;}
  readS32(){return this.readU32()|0;}
  readPointer(){return ptr(this.readU32());}
  writePointer(value){write(this.value,ptr(value).value);return this;}
  readByteArray(length){return Uint8Array.from({length},(_,i)=>this.add(i).readU8()).buffer;}
  readUtf16String(){return '1?127.0.0.1?7001?offline';}
}
function ptr(value){return value instanceof Pointer?value:new Pointer(value);}
function write(address,value,size=4){for(let i=0;i<size;i++)bytes.set(address+i,(value>>>(i*8))&255);}
// Existing core signatures remain independent fixtures. Supplemental UI and
// ordinary-wrapper entries only need mapped fixture bytes here: their exact
// supported-build checks execute as part of the production SCRIPT below.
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
  '0x1378864':'d1e883c00f8d4dd08945e8',
  '0x5aff20':'558bec8b4d088d410183f816772b0fb6',
  '0x555e70':'e9bb533e00',
  '0x940510':'558bec83ec08568bf1e85259c1ff85c0',
  '0x1233840':'558bec8b45088981d80300005dc20400',
  '0x1377b90':'a18cfdf3018b0dbcc5e901566a005068',
  '0x1377c80':'a18cfdf3018b0dbcc5e901576a005068',
  '0x1377900':'a1ecfdf3018b0dbcc5e901566a005068',
  '0x137a170':'558bec6aff681baa760164a100000000',
  '0x137c320':'558bec81ec20010000a1f0f8e60133c5',
  '0x137aef0':'558bec6aff68e662810164a100000000',
  '0x10cf460':'558bec83ec288b4508894dfc3dff0100',
  '0x13767b0':'535633db6a4e83ceff536890fdf30188',
  '0x55e2f0':'558bec6aff68f02e7401'
})){Array.from(Buffer.from(hex,'hex')).forEach((value,i)=>write(Number(address)+i,value,1));}
for(const match of source.matchAll(/check\('(0x[0-9a-f]+)',\s*(\[[^\]]+\])\)/gi)){
  const address=Number(match[1]);
  if(bytes.has(address))continue;
  const expected=vm.runInNewContext(match[2]);
  expected.forEach((value,index)=>write(address+index,value,1));
}
const replacements=new Map();
let allocated=0x1000000;
const Memory={alloc(size){const address=allocated;allocated+=size;for(let at=0;at<size;at++)write(address+at,0,1);return ptr(address);}};
function NativeCallback(callback){return callback;}
function NativeFunction(address){return ptr(address).value===0x9002?()=>0:()=>ptr(0x9000);}
vm.runInNewContext(source,{ptr,NativeFunction,NativeCallback,Memory,Uint8Array,send:event=>events.push(event),
  Process:{arch:'ia32',id:123,getModuleByName:name=>({base:ptr(0x400000),getExportByName:symbol=>ptr(symbol==='send'?0x9001:0x9000)})},
  Interceptor:{attach:(address,callbacks)=>{attachmentOrder.push(address.toUInt32());hooks.set(address.toUInt32(),callbacks);},
    replaceFast:(address,callback)=>{replacements.set(address.toUInt32(),callback);return ptr(0x9002);}}});
assert(replacements.has(0x13df0b0),'production ordinary carrier compatibility is installed');
assert.equal(attachmentOrder.filter(address=>address===0x26531f3).length,2,
  'the tutorial owner and pause observer both retain their scoped ScenePause hook');
function enter(address,args=[],extra={}){const call={threadId:7,returnAddress:ptr(0xdead),context:{ecx:ptr(0)},...extra};hooks.get(address).onEnter.call(call,args.map(ptr));return call;}
function leave(address,call,result=0){const value={value:ptr(result).value,toInt32(){return this.value|0;},toUInt32(){return this.value;},
  toString(){return ptr(this.value).toString();},isNull(){return this.value===0;},add(offset){return ptr(this.value).add(offset);},
  readPointer(){return ptr(this.value).readPointer();},replace(next){this.value=ptr(next).value;}};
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
// Restore only the actual local CMD33 descriptor lookup, preserving its
// original opaque callback parameter and the shared registry's descriptor.
write(0xe100,0xff9ef0);write(0xe104,0x12345678);
const questFrame=frame(1,33),registryBefore=new Map(bytes);
const lookup33=enter(0x93ecf0,[33]);
const restored33=leave(0x93ecf0,lookup33,0xe100);
assert.notEqual(restored33,0xe100);assert.equal(ptr(restored33).readU32(),0x566580);
assert.equal(ptr(restored33+4).readU32(),0x12345678);
assert.equal(ptr(0xe100).readU32(),0xff9ef0,'global registry descriptor is never changed');
const repeated33=leave(0x93ecf0,enter(0x93ecf0,[33]),0xe100);
assert.equal(repeated33,restored33,'immutable callback descriptor is reused');
write(0xe200,0x123400);write(0xe204,7);
assert.equal(leave(0x93ecf0,enter(0x93ecf0,[33]),0xe200),0xe200,'an installed nonstub reader is preserved');
assert.equal(leave(0x93ecf0,enter(0x93ecf0,[289]),0xe100),0xe100,'complete integer lookup key must match, not its low byte');
assert.equal(leave(0x93ecf0,enter(0x93ecf0,[33]),0),0,'null lookup stays null');
leave(0x93e660,questFrame);
assert.equal(leave(0x93ecf0,enter(0x93ecf0,[33]),0xe100),0xe100,'restoration cannot escape its native receive frame');
for(const [cls,id] of [[0,33],[1,34],[1,289]]){
  const scoped=frame(cls,id);assert.equal(leave(0x93ecf0,enter(0x93ecf0,[33]),0xe100),0xe100);
  leave(0x93e660,scoped);
}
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
// The new skill-action diagnostic observes an existing preview; it must
// never grant skills, change input permission or escape its local actor.
const actionActor=0x200000,actionManager=0x210000,actionRuntime=0x220000;
write(0x1f0cd30,actionActor);write(0x1f4efe8,0x230000);
write(0x230000+36,0x240000);write(0x240000+8468,0);
write(actionActor+15972,0);write(actionActor+20248,0);write(actionActor+21135,1,1);
write(actionActor+13100,0);write(actionActor+13108,0);write(actionActor+21944,actionManager);
for(const offset of [120,124,160,164])write(actionManager+offset,0);
for(const offset of [8,12,13,20,132,136])write(actionRuntime+offset,0);
write(actionRuntime+8,1);
const actionSkills=[46,105,107,108,109,110];
for(let i=0;i<actionSkills.length;i++){
  const skill=0x250000+i*0x1000;
  write(actionActor+18208+4*actionSkills[i],skill);
  for(const offset of [1596,1628,1640]){write(skill+offset,0);write(skill+offset+8,0);}
  write(skill+1596+8,i===0?0:10);write(skill+1728,0);write(skill+1732,0);
}
const actionBefore=new Map(bytes),preview=enter(0x9356b0,[],{context:{ecx:ptr(actionRuntime)}});
leave(0x9356b0,preview);
const snapshot=events.find(event=>event.event==='skill-action-preview-snapshot');
assert(snapshot);assert.equal(snapshot.snapshot.state,0);
assert.equal(snapshot.snapshot.skills.find(skill=>skill.id===46).level,0);
assert.equal(snapshot.snapshot.skills.find(skill=>skill.id===109).level,10);
const actionGate=enter(0xf14bb0,[],{context:{ecx:ptr(actionActor)}});
leave(0xf14bb0,actionGate);
assert(events.some(event=>event.event==='skill-action-native-gate'));
const matchAction=enter(0xb3ce50,[],{context:{ecx:ptr(0x254000)}});
leave(0xb3ce50,matchAction,-1);
assert.equal(events.at(-1).event,'skill-action-command-match');
assert.equal(events.at(-1).skillId,109);assert.equal(events.at(-1).result,-1);
assert.deepEqual(bytes,actionBefore,'skill diagnostic must not write levels, state or command permissions');
const eventsBeforeExit=events.length;
leave(0x933b80,{});
leave(0xb3ce50,enter(0xb3ce50,[],{context:{ecx:ptr(0x254000)}}),0);
assert.equal(events.length,eventsBeforeExit,'skill diagnostic cannot outlive its preview');
console.log('PASS notification admission, scoped original CMD33 reader restoration, frame isolation, native state observations, right-gate direction, CMD45 scope');
'''


def main():
    path = Path(__file__).with_name('native_client_compat.py')
    tree = ast.parse(path.read_text(encoding='utf-8'))
    script = next(ast.literal_eval(node.value) for node in tree.body
                  if isinstance(node, ast.Assign)
                  and any(isinstance(target, ast.Name) and target.id == 'SCRIPT'
                          for target in node.targets))
    owner = (path.parent / 'native_tutorial_dialogue_owner.js').read_text(encoding='utf-8')
    insertion_point = 'const frames=new Map();'
    assert script.count(insertion_point) == 1
    combined = script.replace(insertion_point,
        owner + '\ninstallNativeTutorialDialogueOwner({clientHash:"378c3d66ee380e8e662e8c75f4cc87bb3a9e1457010b672cd517d95b1bb64077"});\n'
        + insertion_point, 1)
    assert combined.index('installNativeTutorialDialogueOwner') < combined.index("Interceptor.attach(ptr('0x26531f3')")
    result = subprocess.run(['node', '-e', HARNESS], input=combined, text=True)
    return result.returncode


if __name__ == '__main__':
    sys.exit(main())
