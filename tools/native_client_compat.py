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
const nativeWorldNotifications=new Set([2,3,13,19,22,23,24,26,27,28,29,30,31,36,37,38,105,115,170,339,348,355,414,487]);
Interceptor.attach(ptr('0x93e660'),{
  onEnter(args){
    const stack=frames.get(this.threadId)||[];
    stack.push({packetClass:args[0].readU8(),id:args[0].add(1).readU16()});
    frames.set(this.threadId,stack);
  },
  onLeave(){const stack=frames.get(this.threadId);if(stack){stack.pop();if(!stack.length)frames.delete(this.threadId);}}
});
Interceptor.attach(ptr('0x13de5c0'),{
  onEnter(args){
    const stack=frames.get(this.threadId), frame=stack&&stack[stack.length-1];
    // USERINFO is needed for the actual roster reader. SELECT_CHARACTER's
    // actual ACK must reach sub_55E2F0 too: its error branch clears pending
    // at 0x55EC87 -> 0x1388450. Dropping even a failure ACK locks every button.
    // Preserve all packet integrity/decryption and original ACK semantics.
    // CMD7 must also reach sub_55C130, which performs the native return to
    // the character list after the server has released the active session.
    this.localDispatch=frame&&args[0].toUInt32()===frame.id&&(
      (frame.packetClass===0&&frame.id===2)||(frame.packetClass===1&&[4,7,18,19,31,32,33,34,48,143].includes(frame.id)));
    this.localWorldDispatch=frame&&args[0].toUInt32()===frame.id&&frame.packetClass===0&&
      nativeWorldNotifications.has(frame.id);
    this.frame=frame;
    this.observeWorldGate=frame&&args[0].toUInt32()===frame.id&&frame.packetClass===0&&
    [3,13,19,23,24,26,27,28,29,30,31,36,37,38,105,115,124,170,339,355,414,487].includes(frame.id);
  },
  onLeave(value){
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
    stackPop(pauseCalls,this.threadId);const signature=JSON.stringify(this.record);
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
    if(call&&args[0].toUInt32()===45)send({event:'tutorial-move-command-built',direction:call.direction});}
});
send({ready:true,pid:Process.id,scope:'native85-local original packet readers and tutorial state observations'});
'''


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
        script = session.create_script(SCRIPT)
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
