"""85A loopback-only packet dispatch compatibility for the native Windows host.

No UI input or disk patching. Retains the client's original packet decryption,
CRC, inflate, hash and USERINFO readers. Does not manufacture a role or ACK.
"""
import argparse
import ctypes
from ctypes import wintypes
import hashlib
import json
from pathlib import Path
import sys
import time

sys.path.insert(0, r'D:\devtools\python-frida')
import frida

CLIENT = Path(r'D:\网单\DNF\85A\DNF\Run\DNF.exe')
CLIENT_HASH = '378c3d66ee380e8e662e8c75f4cc87bb3a9e1457010b672cd517d95b1bb64077'
ROOT = Path(__file__).resolve().parent.parent

SCRIPT = r'''
function check(address, expected) {
  const actual=Array.from(new Uint8Array(ptr(address).readByteArray(expected.length)));
  if(actual.some((value,i)=>value!==expected[i]))throw Error('Unsupported 85A client entry '+address);
}
if(Process.arch!=='ia32'||Process.getModuleByName('DNF.exe').base.toUInt32()!==0x400000)
  throw Error('Unsupported 85A module layout');
const commandLine=new NativeFunction(Process.getModuleByName('kernel32.dll').getExportByName('GetCommandLineW'),
  'pointer',[])().readUtf16String();
if(!commandLine.includes('1?127.0.0.1?7001?'))throw Error('Refusing a non-loopback launch');
check('0x13de5c0',[0x55,0x8b,0xec,0x8b,0x49,0x0c,0x8b,0x01,0x8b,0x40,0x40,0x5d,0xff,0xe0]);
check('0x93e660',[0x55,0x8b,0xec,0x6a,0xff,0x68,0xd3,0xef,0x77,0x01]);
check('0x55e2f0',[0x55,0x8b,0xec,0x6a,0xff,0x68,0xf0,0x2e,0x74,0x01]);
check('0x1388450',[0xc6,0x41,0x6c,0x00,0xc2,0x04,0x00]);
check('0x5ac950',[0x55,0x8b,0xec,0x83,0xec,0x18,0x8d,0x45,0xff,0x6a,0x01,0x50]);
check('0xb56180',[0x55,0x8b,0xec,0xa1,0x84,0xc5,0xe9,0x01,0x83,0xec,0x1c,0x57]);
check('0x9c4680',[0x55,0x8b,0xec,0x6a,0xff,0x68,0xb0,0x6f,0x78,0x01]);
check('0x13c78b0',[0x55,0x8b,0xec,0x6a,0xff,0x68,0x20,0xa8,0x81,0x01]);
check('0x581a10',[0x55,0x8b,0xec,0x83,0xec,0x08,0x8d,0x45,0xf8,0x50]);
check('0x26531f3',[0x68,0x34,0x71,0xa2,0xe7,0x51,0x52,0x53]);
check('0xb121b0',[0x55,0x8b,0xec,0x8b,0x4d,0x10,0x83,0xec,0x24]);
check('0x1330e30',[0x55,0x8b,0xec,0x51,0x53,0x8a,0x5d,0x08]);
check('0x6cc8b0',[0x55,0x8b,0xec,0x81,0xc1,0xc0,0x0a,0x00,0x00]);
check('0xabe980',[0x55,0x8b,0xec,0x83,0xec,0x24,0x53,0x56,0x57,0x8d,0x79,0x0c]);
check('0x559450',[0x55,0x8b,0xec]);
check('0x93c2b0',[0x55,0x8b,0xec]);
check('0x1378864',[0xd1,0xe8,0x83,0xc0,0x0f,0x8d,0x4d,0xd0,0x89,0x45,0xe8]);
// sub_13781E0 draws the first tutorial's monster attack marker. Its left
// facing branch subtracts half the monster sprite width in addition to the
// normal 15-pixel anchor; the right branch uses 15. The monster's screen X
// is already centered (sub_ABB900), so remove only this extra compensation.
// This instruction is reached only by that left facing marker branch. The
// following native SHR/ADD and draw retain the 15-pixel anchor, Y and art.
Interceptor.attach(ptr('0x1378864'),{
  onEnter(){this.context.eax=ptr(0);}
});
const frames=new Map();
// NOTI3 owns the player's dungeon state consumed by sub_9C4680. It must
// reach its original reader just like START_MAP and monster death. NOTI487
// is the native dungeon_start notification immediately before START_MAP.
const nativeWorldNotifications=new Set([2,3,13,14,19,22,23,24,26,27,28,29,30,31,36,37,38,53,97,98,99,105,115,170,173,339,348,355,390,414,487]);
Interceptor.attach(ptr('0x93e660'),{
  onEnter(args){
    const stack=frames.get(this.threadId)||[];
    stack.push({packetClass:args[0].readU8(),id:args[0].add(1).readU16()});
    frames.set(this.threadId,stack);
  },
  onLeave(){const stack=frames.get(this.threadId);if(stack){stack.pop();if(!stack.length)frames.delete(this.threadId);}}
});
if (!globalThis.nativeServerDproto) Interceptor.attach(ptr('0x13de5c0'),{
  onEnter(args){
    const stack=frames.get(this.threadId), frame=stack&&stack[stack.length-1];
    this.commandGate=frame&&frame.packetClass===1&&[15,16,37,72,117,132].includes(frame.id)
      ?{id:frame.id,argument:args[0].toUInt32(),caller:this.returnAddress.toString()}:null;
    // USERINFO is needed for the actual roster reader. SELECT_CHARACTER's
    // actual ACK must reach sub_55E2F0 too: its error branch clears pending
    // at 0x55EC87 -> 0x1388450. Dropping even a failure ACK locks every button.
    // Preserve all packet integrity/decryption and original ACK semantics.
    // CMD7 must also reach sub_55C130, which performs the native return to
    // the character list after the server has released the active session.
    this.localDispatch=frame&&args[0].toUInt32()===frame.id&&(
      (frame.packetClass===0&&frame.id===2)||(frame.packetClass===1&&[4,7,16,18,19,28,29,31,32,33,34,48,64,72,94,95,96,134,143,195,312,321].includes(frame.id)));
    this.localWorldDispatch=frame&&args[0].toUInt32()===frame.id&&frame.packetClass===0&&
      nativeWorldNotifications.has(frame.id);
    this.frame=frame;
    this.observeWorldGate=frame&&args[0].toUInt32()===frame.id&&frame.packetClass===0&&
    [3,13,19,23,24,26,27,28,29,30,31,36,37,38,105,115,124,170,339,355,414,487].includes(frame.id);
  },
  onLeave(value){
    if(this.commandGate)send({event:'command-dispatch-gate',...this.commandGate,result:value.toInt32()});
    if(this.observeWorldGate)send({event:'world-dispatch-gate',packetClass:this.frame.packetClass,
      id:this.frame.id,result:value.toInt32()});
    if(this.localWorldDispatch&&value.toInt32()===0){
      value.replace(1);send({event:'local-world-dispatch-enabled',packetClass:this.frame.packetClass,id:this.frame.id});
    }
    if(this.localDispatch&&value.toInt32()===0){
      value.replace(1);send({event:'local-lobby-dispatch-enabled',packetClass:this.frame.packetClass,id:this.frame.id});
    }
  }
});
// Observe ACK delivery at each real consumer. A TX on the host and even an
// accepted outer packet gate do not prove the command callback executed.
Interceptor.attach(ptr('0x93c2b0'),{
  onEnter(args){
    try{
      const id=args[0].add(1).readU16();
      if([15,16,37,72,117,132].includes(id))send({event:'command-dispatch-entered',id,
        status:args[1].toUInt32()&255,error:args[2].toUInt32()&255});
    }catch(e){}
  }
});
Interceptor.attach(ptr('0x559450'),{
  onEnter(args){this.record={status:args[1].toUInt32()&255,error:args[2].toUInt32()&255};
    send({event:'select-dungeon-ack-entered',...this.record});},
  onLeave(){send({event:'select-dungeon-ack-returned',...this.record});}
});
Interceptor.attach(ptr('0x138c9c0'),{
  onEnter(){this.window=this.context.ecx;},
  onLeave(){send({event:'roster-ready',ready:this.window.add(0x3c).readU8(),
    count:this.window.add(0x48).readPointer().sub(this.window.add(0x44).readPointer()).toInt32()/4});}
});
Interceptor.attach(ptr('0x55e2f0'),{
  onEnter(args){this.status=args[1].toUInt32()&255;this.error=args[2].toUInt32()&255;},
  onLeave(){send({event:'select-character-ack-consumed',status:this.status,error:this.error});}
});
Interceptor.attach(ptr('0x1388450'),{
  onEnter(){this.window=this.context.ecx;},
  onLeave(){send({event:'select-pending-cleared',pending:this.window.add(0x6c).readU8()});}
});
// Observe the original death consumer as well as the outer dispatch gate.
// A server TX alone cannot prove event 3 and tutorial cleanup ran locally.
Interceptor.attach(ptr('0x583060'),{
  onEnter(){send({event:'tutorial-death-reader-entered'});},
  onLeave(){send({event:'tutorial-death-reader-returned'});}
});

// Observe state through the client's own UID lookup and state reader.
// Never set the state from a probe: that would hide a missing notification
// or a UID/object-registration failure. Per-thread stacks preserve nesting.
const stateReaders=new Map(), gateCalls=new Map();
function stackPush(map,tid,value){const stack=map.get(tid)||[];stack.push(value);map.set(tid,stack);}
function stackTop(map,tid){const stack=map.get(tid);return stack&&stack[stack.length-1];}
function stackPop(map,tid){const stack=map.get(tid);if(!stack)return;stack.pop();if(!stack.length)map.delete(tid);}
function readState(object){try{return object.isNull()?null:object.add(0x30).readU32();}catch(e){return null;}}
// NOTI170 is only one pause source. Escalade tutorial UI185 also calls
// ScenePause locally (sub_137BA80), without CMD191. Trace both through the
// original protected function, its actor loop, and the global timer owner.
// Offsets 0x4c/0x88 were read by isolated emulation of the protected body;
// animation+0x384 bit4 is written by sub_1330E30. Actual game actors use
// a separate owner, sub_ABE980's virtual+376 calls. These hooks never set a flag.
const pauseReaders=new Map(), pauseCalls=new Map();
let lastPauseSignature='';
function safePointer(object,offset){try{return object.add(offset).readPointer().toString();}catch(e){return null;}}
function animationPaused(object){try{return (object.add(0x384).readU32()&4)!==0;}catch(e){return null;}}
Interceptor.attach(ptr('0x581a10'),{
  onEnter(){
    let fields=null;
    try{const body=ptr('0x1f706f0').readPointer();fields={uid:body.readU16(),state:body.add(2).readU8(),type:body.add(3).readU8()};}catch(e){}
    this.record={fields,pauseCalls:0};stackPush(pauseReaders,this.threadId,this.record);
    send({event:'story-pause-reader-entered',fields});
  },
  onLeave(){stackPop(pauseReaders,this.threadId);send({event:'story-pause-reader-returned',...this.record});}
});
Interceptor.attach(ptr('0x26531f3'),{
  onEnter(args){
    const scene=this.context.ecx,reader=stackTop(pauseReaders,this.threadId);
    if(reader)reader.pauseCalls++;
    this.record={scene:scene.toString(),paused:args[0].toInt32(),caller:this.returnAddress.toString(),
      objects:safePointer(scene,0x4c),activeObjects:safePointer(scene,0x88),animations:0,mismatches:0,timerCalls:[]};
    stackPush(pauseCalls,this.threadId,this.record);
  },
  onLeave(){
    stackPop(pauseCalls,this.threadId);
    // GlobalTutorial ticks call resume every frame. Actor/animation counts
    // fluctuate while nothing changes in pause ownership, so comparing the
    // entire record flooded the trace and added needless per-frame I/O.
    const {scene,paused,caller,objects,activeObjects,mismatches,timerCalls,owner,activeActorOwner}=this.record;
    const signature=JSON.stringify({scene,paused,caller,objects,activeObjects,mismatches,timerCalls,owner,
      actorPaused:activeActorOwner&&activeActorOwner.paused});
    if(signature!==lastPauseSignature){lastPauseSignature=signature;send({event:'native-scene-pause-returned',...this.record});}
  }
});
Interceptor.attach(ptr('0xb121b0'),{
  onEnter(args){const call=stackTop(pauseCalls,this.threadId);if(call)
    call.owner={paused:args[0].toInt32(),objects:args[1].toString(),activeObjects:args[2].toString()};}
});
Interceptor.attach(ptr('0x1330e30'),{
  onEnter(args){this.call=stackTop(pauseCalls,this.threadId);this.animation=this.context.ecx;this.request=(args[0].toUInt32()&255)!==0;},
  onLeave(){if(this.call){this.call.animations++;if(animationPaused(this.animation)!==this.request)this.call.mismatches++;}}
});
Interceptor.attach(ptr('0xabe980'),{
  onEnter(args){
    const call=stackTop(pauseCalls,this.threadId);if(!call)return;
    const group=this.context.ecx;
    const record={owner:group.toString(),paused:args[0].toUInt32()&255,count:null,includesLocalPlayer:null};
    try{
      // sub_ABE980 iterates the checked vector at group+12;
      // sub_876520/6AF8C0 read its begin+4 and end+8.
      const begin=group.add(16).readPointer(),end=group.add(20).readPointer();
      const count=end.sub(begin).toInt32()/4;
      if(Number.isInteger(count)&&count>=0&&count<=4096){
        const local=ptr('0x1f0cd30').readPointer();record.count=count;record.includesLocalPlayer=false;
        for(let i=0;i<count;i++)if(begin.add(i*4).readPointer().toUInt32()===local.toUInt32())record.includesLocalPlayer=true;
      }
    }catch(e){}
    call.activeActorOwner=record;
  }
});
Interceptor.attach(ptr('0x6cc8b0'),{
  onEnter(args){const call=stackTop(pauseCalls,this.threadId);if(call)
    call.timerCalls.push({owner:this.context.ecx.toString(),paused:args[0].toUInt32()&255});}
});
Interceptor.attach(ptr('0x5ac950'),{
  onEnter(){this.records=[];stackPush(stateReaders,this.threadId,this.records);
    send({event:'user-state-reader-entered'});},
  onLeave(){stackPop(stateReaders,this.threadId);
    send({event:'user-state-reader-returned',members:this.records.map(member=>({
      uid:member.uid,object:member.object.toString(),before:member.before,after:readState(member.object)}))});}
});
let lastGateDecision='';
function emitGateDecision(call,player){
  const record={event:'tutorial-gate-decision',direction:call.direction,
    flags1600:call.flags,ordinaryDirectionEnabled:call.direction<4&&
      (call.flags&[4,1,2,8][call.direction])!==0,
    specialGateEnabled:call.special,transitionPending:call.pending,
    player:player.toString(),playerState:readState(player),candidateCount:call.candidateCount};
  const signature=JSON.stringify(record);
  if(signature!==lastGateDecision){lastGateDecision=signature;send(record);}
}
Interceptor.attach(ptr('0xb56180'),{
  onEnter(args){this.records=stackTop(stateReaders,this.threadId);this.uid=args[0].toUInt32()&0xffff;},
  onLeave(object){if(this.records)this.records.push({uid:this.uid,object:ptr(object.toString()),before:readState(object)});}
});
Interceptor.attach(ptr('0x9c4680'),{
  onEnter(args){
    // a3 is [esp+4] (args[0]). EBX is a scratch MaskId, not direction.
    const self=this.context.ecx;
    this.call={direction:args[0].toInt32(),flags:self.add(1600).readU8(),
      special:self.add(1868).readU8(),pending:self.add(1756).readU8(),
      candidateCount:args[3].sub(args[2]).toInt32()/4};
    stackPush(gateCalls,this.threadId,this.call);
    const manager=ptr('0x1e9c584').readPointer();
    const player=manager.isNull()?ptr(0):manager.add(84).readPointer();
    emitGateDecision(this.call,player);
  },
  onLeave(){stackPop(gateCalls,this.threadId);}
});
Interceptor.attach(ptr('0x13c78b0'),{
  onEnter(args){const call=stackTop(gateCalls,this.threadId);
    if(call&&args[0].toUInt32()===45)send({event:'tutorial-move-command-built',direction:call.direction});
    if(args[0].toUInt32()===42){
      // Observe this ordinary writer entry already used by the compatibility
      // layer. Never relocate the protected submit entry or its caller's
      // CALL instruction: that code depends on original return addresses.
      const record={event:'giveup-command-built',caller:this.returnAddress.toString()};
      try{const writer=this.context.ecx;record.connected=writer.add(8).readU8();
        record.staging=writer.add(3584608).readPointer().toString();
        record.applicationBytes=writer.add(3584600).readU32();}catch(e){}
      send(record);
    }
  }
});
// Record only the actual outgoing CMD42 header, without touching the submit
// path or logging payloads from unrelated commands.
Interceptor.attach(Process.getModuleByName('ws2_32.dll').getExportByName('send'),{
  onEnter(args){
    this.returnFrame=false;
    try{let at=0;const bytes=args[2].toInt32(),buffer=args[1];
      while(at+13<=bytes){
        const packet=buffer.add(at),length=packet.add(3).readU32();
        if(length<13||length>716800||at+length>bytes)break;
        if(packet.readU8()===1&&packet.add(1).readU16()===42){this.returnFrame=true;
          send({event:'giveup-socket-send',frameBytes:length,writeBytes:bytes});}
        at+=length;
      }
    }catch(e){}
  },
  onLeave(result){if(this.returnFrame)send({event:'giveup-socket-send-returned',bytes:result.toInt32()});}
});
// Observe GlobalTutorial's own lifecycle without changing its temporary
// preview, phase, dialogue, or exit decisions. IDA 2026-11-17 identifies the
// singleton as {config,active,runtime}, and runtime+8 as the room phase.
check('0x933ad0',[0x55,0x8b,0xec,0x53,0x56,0x57,0x8b,0x7d,0x08,0x33,0xdb,0x8b]);
check('0x933b80',[0x55,0x8b,0xec,0x53,0x56,0x8b,0xf1,0x8b,0x0d,0x30,0xcd,0xf0]);
check('0x935820',[0x55,0x8b,0xec,0x56,0x8b,0xf1,0x83,0x7e,0x08,0x00,0x75,0x07]);
check('0x9356b0',[0x55,0x8b,0xec,0x6a,0xff,0x68,0x1b,0xe4,0x77,0x01,0x64,0xa1]);
check('0x5817c0',[0x55,0x8b,0xec,0x83,0xec,0x08,0x8d,0x45,0xff,0x6a,0x01,0x50]);
function globalRuntimeSnapshot(runtime){
  if(runtime.isNull())return null;
  try{return {runtime:runtime.toString(),phase:runtime.add(8).readS32(),
    entryRequested:runtime.add(12).readU8(),exitRequested:runtime.add(13).readU8(),
    dialogueIndex:runtime.add(20).readS32(),selectedAdvance:runtime.add(132).readS32(),
    clearNotified:runtime.add(136).readU8()};}catch(e){return {runtime:runtime.toString(),unreadable:true};}
}
function globalOwnerSnapshot(owner){
  try{return {owner:owner.toString(),active:owner.add(4).readU32(),
    ...globalRuntimeSnapshot(owner.add(8).readPointer())};}catch(e){return {owner:owner.toString(),unreadable:true};}
}
Interceptor.attach(ptr('0x933ad0'),{
  onEnter(args){this.owner=this.context.ecx;this.incoming=args[0].toString();},
  onLeave(){send({event:'global-tutorial-owner-entered',incoming:this.incoming,...globalOwnerSnapshot(this.owner)});}
});
Interceptor.attach(ptr('0x933b80'),{
  onEnter(args){this.owner=this.context.ecx;this.dungeon=args[0].toInt32();this.before=globalOwnerSnapshot(this.owner);},
  onLeave(){send({event:'global-tutorial-owner-exit',dungeon:this.dungeon,before:this.before,after:globalOwnerSnapshot(this.owner)});}
});
Interceptor.attach(ptr('0x935820'),{
  onEnter(args){this.runtime=this.context.ecx;this.advancePhase=args[0].toUInt32()&255;this.before=globalRuntimeSnapshot(this.runtime);},
  onLeave(){send({event:'global-tutorial-room-phase',advancePhase:this.advancePhase,before:this.before,after:globalRuntimeSnapshot(this.runtime)});}
});
Interceptor.attach(ptr('0x9356b0'),{
  onEnter(args){this.runtime=this.context.ecx;this.advance=args[0].toInt32();},
  onLeave(){send({event:'global-tutorial-preview-applied',advance:this.advance,...globalRuntimeSnapshot(this.runtime)});}
});
Interceptor.attach(ptr('0x5817c0'),{
  onEnter(){
    this.fields=null;
    try{const body=ptr('0x1f706f0').readPointer(),success=body.readU8();
      this.fields=success?{success,depleted:body.add(1).readU8(),monsterUid:body.add(2).readU16()}
        :{success,error:body.add(1).readU8()};}catch(e){}
  },
  onLeave(){send({event:'boss-die-check-reader-returned',fields:this.fields});}
});
// Observe original intro UI owners; do not relocate protected submit calls.
// No RPC calls into the client and no writes to fields or return values.
check('0x871230',[0x55,0x8b,0xec,0x53,0x8b,0x5d,0x08,0x56,0x57,0x33,0xff,0x8b]);
check('0x13767b0',[0x53,0x56,0x33,0xdb,0x6a,0x4e,0x83,0xce,0xff,0x53,0x68,0x90]);
check('0x137ec40',[0x55,0x8b,0xec,0x6a,0xff,0x68,0xf1,0x65,0x81,0x01,0x64,0xa1]);
check('0x11feb80',[0x56,0x6a,0xff,0x6a,0xff,0x6a,0x00,0x6a,0x00,0x6a,0xff,0x68]);
check('0x11fe650',[0x55,0x8b,0xec,0x6a,0xff,0x68,0xb8,0x1b,0x80,0x01,0x64,0xa1]);
check('0x10cf460',[0x55,0x8b,0xec,0x83,0xec,0x28,0x8b,0x45,0x08,0x89,0x4d,0xfc]);
check('0x11fe170',[0x55,0x8b,0xec,0x56,0x8b,0xf1,0xe8,0xb5,0xfe,0xff,0xff,0xf6]);
function introStateSnapshot(){
 const r={stage:null,cachedRole:null,cachedJob:null};
 try{r.stage=ptr('0x1f3fd80').readS32();
  const manager=ptr('0x1e9c584').readPointer(),role=manager.add(84).readPointer();
  r.cachedRole=role.toString();if(!role.isNull())r.cachedJob=role.add(20).readS32();
 }catch(e){}return r;
}
function introComicSnapshot(self){
 try{return {ui:self.toString(),resource:self.add(644).readPointer().toString(),
  frameCount:self.add(464).readS32(),frameIndex:self.add(460).readS32()};}
 catch(e){return {ui:self.toString(),unreadable:true};}
}
Interceptor.attach(ptr('0x13767b0'),{
 onEnter(){this.before=introStateSnapshot();},
 onLeave(){send({event:'intro-flags-reset',before:this.before,after:introStateSnapshot()});}
});
Interceptor.attach(ptr('0x137ec40'),{
 onEnter(){send({event:'intro-stage-zero-entered',...introStateSnapshot()});},
 onLeave(){send({event:'intro-stage-zero-returned',...introStateSnapshot()});}
});
Interceptor.attach(ptr('0x11fe650'),{
 onEnter(){this.ui=this.context.ecx;this.state=introStateSnapshot();},
 onLeave(){send({event:'intro-comic-resource-loaded',...this.state,...introComicSnapshot(this.ui)});}
});
Interceptor.attach(ptr('0x11feb80'),{
 onEnter(){this.ui=this.context.ecx;},
 onLeave(result){send({event:'intro-comic-initialized',accepted:result.toUInt32()&255,
  ...introStateSnapshot(),...introComicSnapshot(this.ui)});}
});
Interceptor.attach(ptr('0x871230'),{
 onEnter(args){
  this.record={caller:this.returnAddress.toString(),path:null,...introStateSnapshot()};
  try{const data=args[0];if(!data.isNull()){
   const length=data.add(20).readU32(),capacity=data.add(24).readU32();
   if(length<2048){const buffer=capacity<8?data.add(4):data.add(4).readPointer();this.record.path=buffer.readUtf16String(length);}
  }}catch(e){}
 },
 onLeave(result){send({event:'intro-movie-initialized',...this.record,accepted:result.toUInt32()&255});}
});
Interceptor.attach(ptr('0x10cf460'),{
 onEnter(args){const uiId=args[0].toInt32();if(uiId===197||uiId===370)
  send({event:'intro-ui-close-requested',uiId,caller:this.returnAddress.toString(),...introStateSnapshot()});}
});
Interceptor.attach(ptr('0x11fe170'),{
 onEnter(){send({event:'intro-comic-destroyed',caller:this.returnAddress.toString(),...introComicSnapshot(this.context.ecx),...introStateSnapshot()});}
});

// CMD42 normal-carrier delivery was verified in the live client/server
// session (sequence480, 2026-11-17). NPC-trigger and reward requests use
// the same ordinary wrapper. Their complete field grammars below preserve
// all native quest ownership, trigger and reward checks on the server.
// This code runs after the process identity/hash/layout/loopback guards.
// Reviewed local business carriers only. This requests the original normal
// Cipher/CRC/sequence/socket path; it never fabricates or submits a command.
check('0x13df0b0', [0x55,0x8b,0xec,0x6a,0xff,0x68,0x60,0xd0,0x81,0x01,0x64,0xa1]);
let nativeOutgoingWrapper;
const outgoingWrapperArgs=['pointer','pointer','uint32','uint32','pointer'];
const outgoingWrapperReplacement=new NativeCallback(function(owner,packet,totalLength,sequence,output){
  let command=null;
  try{
    const taskOwner=ptr('0x1f440bc').readPointer();
    if(owner.equals(taskOwner)&&!packet.isNull()&&!output.isNull()
      &&packet.readU8()===1&&output.readPointer().isNull()){
      const id=packet.add(1).readU16();
      if(id===42&&totalLength===13)command=id;
      // B1D410's ordinary meet-NPC branch: echo33/u16 quest/u8 flags0.
      // Other trigger grammars retain their original plug-in path.
      else if(id===33&&totalLength===18&&packet.add(13).readU16()===33
        &&packet.add(17).readU8()===0)command=id;
      // B200A0: echo34/u16 quest/i16 selected reward/i16 multiplier.
      // Reward ownership and multiplier rules remain server business checks.
      else if(id===34&&totalLength===21&&packet.add(13).readU16()===34)command=id;
    }
  }catch(e){}
  if(command!==null){
    send({event:'local-outgoing-wrapper-bypassed',id:command,totalLength,
      sequence,reason:'normal-native-packet-path-in-local-loopback-session'});
    return 0;
  }
  return nativeOutgoingWrapper(owner,packet,totalLength,sequence,output);
},'int',outgoingWrapperArgs,'thiscall');
if (!globalThis.nativeServerDproto) {
  const outgoingWrapperTrampoline=Interceptor.replaceFast(ptr('0x13df0b0'),outgoingWrapperReplacement);
  nativeOutgoingWrapper=new NativeFunction(outgoingWrapperTrampoline,'int',outgoingWrapperArgs,'thiscall');
}

// The original command registry first installs the complete CMD33 consumer
// (57EA40 -> 566580), then 93EBC0 overwrites that exact integer key with a
// one-byte RET stub. The real consumer applies the server's quest/trigger
// result and refreshes completion UI. Restore only this callback lookup in
// a verified local CMD33 response; leave the global registry untouched.
check('0x93ecf0',[0x55,0x8b,0xec,0x83,0xec,0x18,0x56,0x8b,0xf1,0x8d,0x45,0x08]);
check('0x566580',[0x55,0x8b,0xec,0x51,0x80,0x7d,0x0c,0x00,0x74,0x75,0x8d,0x45]);
check('0xff9ef0',[0xc3]);
const localQuestTriggerReaders=new Map();
Interceptor.attach(ptr('0x93ecf0'),{
  onEnter(args){
    const stack=frames.get(this.threadId),frame=stack&&stack[stack.length-1];
    this.restoreQuestTrigger=frame&&frame.packetClass===1&&frame.id===33&&args[0].toUInt32()===33;
  },
  onLeave(descriptor){
    if(!this.restoreQuestTrigger||descriptor.isNull())return;
    try{
      if(!descriptor.readPointer().equals(ptr('0xff9ef0')))return;
      const parameter=descriptor.add(4).readPointer(),key=descriptor.toString()+':'+parameter.toString();
      let restored=localQuestTriggerReaders.get(key);
      if(!restored){
        restored=Memory.alloc(8);
        restored.writePointer(ptr('0x566580'));
        restored.add(4).writePointer(parameter);
        localQuestTriggerReaders.set(key,restored);
      }
      descriptor.replace(restored);
      send({event:'local-quest-trigger-reader-restored',id:33,reader:'0x566580'});
    }catch(e){send({event:'local-quest-trigger-reader-unavailable',reason:String(e)});}
  }
});
Interceptor.attach(ptr('0x566580'),{
  onEnter(args){
    const stack=frames.get(this.threadId),frame=stack&&stack[stack.length-1];
    this.localQuestResponse=frame&&frame.packetClass===1&&frame.id===33
      ?{success:args[1].toUInt32()&255}:null;
  },
  onLeave(){if(this.localQuestResponse)
    send({event:'local-quest-trigger-response-consumed',...this.localQuestResponse});}
});

// Read-only evidence for the next manually controlled GlobalTutorial test.
// Integrate after compat's check/globalRuntimeSnapshot helpers; no NativeFunction,
// native calls, field writes, return substitution or UI input are performed here.
check('0xf14bb0',[0x55,0x8b,0xec,0x83,0xec,0x0c,0x56,0x8b,0xf1]);
check('0xb3ce50',[0x55,0x8b,0xec,0x83,0xec,0x20,0x53,0x56,0x8b,0xd9,0x57]);
let skillActionRuntime=ptr(0),skillActionLastGate='',skillActionGateKey='',skillActionGateTime=0;
function skillActionMask(header){
  const id=header.readU32(),manager=ptr('0x1f4efe8').readPointer();
  const block=manager.add(36+4*(id>>>16)).readPointer();
  const check=block.add(8468+4*(id&65535)).readU32(),key=check&65535;
  return (header.add(8).readU32()^(key|(key<<16)))>>>0;
}
function skillActionContext(actor){
  if(skillActionRuntime.isNull()||actor.isNull()
    ||!actor.equals(ptr('0x1f0cd30').readPointer())||actor.add(15972).readU32()!==0)return null;
  return {actor:actor.toString(),tree:actor.add(20248).readU32(),
    state:skillActionMask(actor.add(13100)),inputFlag:actor.add(21135).readU8(),
    tutorial:globalRuntimeSnapshot(skillActionRuntime)};
}
function skillActionSnapshot(actor){
  const context=skillActionContext(actor);if(!context||context.tree>1)return null;
  const manager=actor.add(21944).readPointer();
  let allBegin=ptr(0),allCount=0,treeBegin=ptr(0),treeCount=0;
  if(!manager.isNull()){
    allBegin=manager.add(120).readPointer();
    allCount=manager.add(124).readPointer().sub(allBegin).toInt32()/4;
    treeBegin=manager.add(160+20*context.tree).readPointer();
    treeCount=manager.add(164+20*context.tree).readPointer().sub(treeBegin).toInt32()/4;
    if(allCount<0||allCount>255||treeCount<0||treeCount>255)throw Error('Invalid skill table bounds');
  }
  const skills=[];
  for(const id of [46,105,107,108,109,110]){
    const skill=actor.add(18208+1020*context.tree+4*id).readPointer();
    if(skill.isNull()){skills.push({id,missing:true});continue;}
    const begin=skill.add(1728).readPointer(),count=skill.add(1732).readPointer().sub(begin).toInt32()/8;
    if(count<0||count>16)throw Error('Invalid skill command bounds');
    const commands=[];for(let i=0;i<count;i++){
      const command=begin.add(8*i).readPointer();
      commands.push({pointer:command.toString(),enabled:command.isNull()?null:command.add(48).readU8()});
    }
    const allSlots=[],treeSlots=[];
    for(let i=0;i<allCount;i++)if(allBegin.add(4*i).readPointer().equals(skill))allSlots.push(i);
    for(let i=0;i<treeCount;i++)if(treeBegin.add(4*i).readPointer().equals(skill))treeSlots.push(i);
    skills.push({id,pointer:skill.toString(),level:skillActionMask(skill.add(1596)),
      allowed:skillActionMask(skill.add(1628)),locked:skillActionMask(skill.add(1640)),
      commands,allSlots,treeSlots});
  }
  return {...context,skills};
}
Interceptor.attach(ptr('0x9356b0'),{
  onEnter(){skillActionRuntime=this.context.ecx;skillActionLastGate='';},
  onLeave(){try{const snapshot=skillActionSnapshot(ptr('0x1f0cd30').readPointer());
    if(snapshot)send({event:'skill-action-preview-snapshot',snapshot});}
    catch(error){send({event:'skill-action-observer-error',source:'preview',reason:String(error)});}}
});
Interceptor.attach(ptr('0x933b80'),{
  onLeave(){skillActionRuntime=ptr(0);skillActionLastGate='';}
});
Interceptor.attach(ptr('0xf14bb0'),{
  onEnter(){try{
    this.actor=this.context.ecx;
    const current=skillActionContext(this.actor);if(!current)return;
    const key=current.actor+':'+current.tree+':'+current.state+':'+current.inputFlag;
    const now=Date.now();
    // State transitions are sampled immediately; unchanged per-frame gates
    // take a detailed snapshot at most once a second.
    if(key===skillActionGateKey&&now-skillActionGateTime<1000)return;
    skillActionGateKey=key;skillActionGateTime=now;
    this.before=skillActionSnapshot(this.actor);
  }catch(error){this.before=null;}},
  onLeave(){if(!this.before)return;try{
    const after=skillActionSnapshot(this.actor),signature=JSON.stringify(after);
    if(signature!==skillActionLastGate){skillActionLastGate=signature;
      send({event:'skill-action-native-gate',before:this.before,after});}
    }catch(error){send({event:'skill-action-observer-error',source:'gate',reason:String(error)});}}
});
Interceptor.attach(ptr('0xb3ce50'),{
  onEnter(){try{
    const actor=ptr('0x1f0cd30').readPointer(),snapshot=skillActionSnapshot(actor);
    if(!snapshot)return;
    const skill=snapshot.skills.find(x=>x.pointer===this.context.ecx.toString());
    if(skill)this.record={skillId:skill.id,before:snapshot};
    }catch(error){}},
  onLeave(value){if(this.record)send({event:'skill-action-command-match',...this.record,result:value.toInt32()});}
});

'''

# Install the tutorial owner before the observer hook patches ScenePause's
# entry bytes. Both hooks observe the original call but only the owner must
# validate the supported build signature.
dialogue_owner = (ROOT / 'tools/native_tutorial_dialogue_owner.js').read_text(encoding='utf-8')
dialogue_install = '\n' + dialogue_owner + '\ninstallNativeTutorialDialogueOwner({clientHash:"' + CLIENT_HASH + '"});\n'
insertion_point = 'const frames=new Map();'
if SCRIPT.count(insertion_point) != 1:
    raise RuntimeError('Tutorial dialogue owner insertion point changed')
SCRIPT = SCRIPT.replace(insertion_point, dialogue_install + insertion_point, 1)
SCRIPT += "send({ready:true,pid:Process.id,scope:'native85-local original packet readers and tutorial dialogue owner'});\n"


def process_identity(pid):
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(wintypes.FILETIME)] * 4
    kernel.QueryFullProcessImageNameW.argtypes = [wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    handle = kernel.OpenProcess(0x1000, False, pid)
    if not handle:
        raise ProcessLookupError(pid)
    try:
        times = [wintypes.FILETIME() for _ in range(4)]
        if not kernel.GetProcessTimes(handle, *[ctypes.byref(t) for t in times]):
            raise ctypes.WinError(ctypes.get_last_error())
        size = wintypes.DWORD(32768)
        path = ctypes.create_unicode_buffer(size.value)
        if not kernel.QueryFullProcessImageNameW(handle, 0, path, ctypes.byref(size)):
            raise ctypes.WinError(ctypes.get_last_error())
        # FILETIME epoch 1601 -> DateTime ticks epoch 0001.
        ticks = (times[0].dwHighDateTime << 32 | times[0].dwLowDateTime) + 504911232000000000
        return Path(path.value), ticks
    finally:
        kernel.CloseHandle(handle)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--state', type=Path, default=ROOT / '_tmp/native-session.json')
    parser.add_argument('--native-server-dproto', action='store_true')
    parser.add_argument('--out', type=Path, default=ROOT / '_tmp/native-client-compat.jsonl')
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    state = json.loads(args.state.read_text(encoding='utf-8-sig'))
    client_path, client_ticks = process_identity(state['clientPid'])
    server_path, server_ticks = process_identity(state['serverPid'])
    if (client_path != CLIENT or client_ticks != state['clientStartTicks']
            or server_path.name.lower() != 'dotnet.exe' or server_ticks != state['serverStartTicks']
            or Path(state['runtime']).resolve() != ROOT / 'runtime85'):
        raise RuntimeError('Refusing an unowned process/session')
    if hashlib.sha256(CLIENT.read_bytes()).hexdigest() != CLIENT_HASH:
        raise RuntimeError('Refusing an unknown client version')
    session = frida.attach(state['clientPid'])
    ended = False
    with args.out.open('a', encoding='utf-8') as output:
        def log(value):
            output.write(json.dumps({'time': time.time(), **value}, ensure_ascii=False) + '\n')
            output.flush()
            print(json.dumps(value, ensure_ascii=False), flush=True)

        def detached(reason, crash):
            nonlocal ended
            ended = True
            log({'event': 'detached', 'reason': reason})

        session.on('detached', detached)
        prefix = 'globalThis.nativeServerDproto=true;\n' if args.native_server_dproto else ''
        script = session.create_script(prefix + SCRIPT)
        script.on('message', lambda message, data: log({'message': message}))
        script.load()
        log({'event': 'attached', 'clientPid': state['clientPid'], 'clientStartTicks': client_ticks})
        try:
            while not ended:
                time.sleep(1)
                try:
                    if process_identity(state['serverPid'])[1] != server_ticks:
                        break
                except ProcessLookupError:
                    break
        finally:
            try:
                session.detach()
            except frida.InvalidOperationError:
                pass


if __name__ == '__main__':
    main()
