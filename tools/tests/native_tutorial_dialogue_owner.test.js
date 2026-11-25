'use strict';
// Runs only a JavaScript model. No Frida process attachment or game launch.
const assert = require('node:assert/strict');
const {installNativeTutorialDialogueOwner, supportedClientSha256} = require('../native_tutorial_dialogue_owner.js');
const memory = new Map(), hooks = new Map(), events = [], applied = [];
const fixtures = {
  '0x26531f3':'683471a2e7515253', '0x5aff20':'558bec8b4d088d410183f816772b0fb6',
  '0x555e70':'e9bb533e00', '0x940510':'558bec83ec08568bf1e85259c1ff85c0',
  '0x1233840':'558bec8b45088981d80300005dc20400',
  '0x1377b90':'a18cfdf3018b0dbcc5e901566a005068',
  '0x1377c80':'a18cfdf3018b0dbcc5e901576a005068',
  '0x1377900':'a1ecfdf3018b0dbcc5e901566a005068',
  '0x137a170':'558bec6aff681baa760164a100000000',
  '0x137c320':'558bec81ec20010000a1f0f8e60133c5',
  '0x137aef0':'558bec6aff68e662810164a100000000',
  '0x10cf460':'558bec83ec288b4508894dfc3dff0100',
  '0x13767b0':'535633db6a4e83ceff536890fdf30188', '0x55e2f0':'558bec6aff68f02e7401'
};
class Pointer {
  constructor(value) { this.value = Number(value) >>> 0; }
  add(value) { return ptr(this.value + Number(value)); }
  sub(other) { return ptr(this.value - ptr(other).value); }
  toUInt32() { return this.value; }
  toInt32() { return this.value | 0; }
  toString() { return '0x' + this.value.toString(16); }
  isNull() { return this.value === 0; }
  readU8() { assert(memory.has(this.value), 'Unexpected read at ' + this); return memory.get(this.value); }
  readU32() { let value = 0; for (let i = 0; i < 4; i++) value |= this.add(i).readU8() << (i * 8); return value >>> 0; }
  readS32() { return this.readU32() | 0; }
  readPointer() { return ptr(this.readU32()); }
  readByteArray(length) { return Uint8Array.from({length}, (_, i) => this.add(i).readU8()).buffer; }
}
function ptr(value) { return value instanceof Pointer ? value : new Pointer(value); }
function write(address, value, size = 4) {
  for (let i = 0; i < size; i++) memory.set(Number(address) + i, (value >>> (i * 8)) & 255);
}
for (const [address, bytes] of Object.entries(fixtures))
  Array.from(Buffer.from(bytes, 'hex')).forEach((byte, i) => write(Number(address) + i, byte, 1));
let scene = ptr(0x40000), actor = ptr(0x50000), state = 3;
const uiManager = 0x60000, registry = 0x70000, dialog = 0x80000;
write(0x1e9c5bc, uiManager); write(0x1f0cd30, actor.value);
function registryItems(items) {
  write(uiManager + 3916, registry); write(uiManager + 3920, registry + items.length * 4);
  items.forEach((item, i) => write(registry + i * 4, item));
}
registryItems([]);
function enter(address, args = [], values = {}) {
  const call = {threadId:7, context:{ecx:ptr(0)}, returnAddress:ptr(0xdead), ...values};
  const nativeArgs = args.map(ptr);
  const callback = hooks.get(Number(address));
  if (callback && callback.onEnter) callback.onEnter.call(call, nativeArgs);
  return {call, nativeArgs};
}
function leave(address, invocation) {
  const callback = hooks.get(Number(address));
  if (callback && callback.onLeave) callback.onLeave.call(invocation.call, ptr(0));
}
function nativePause(request, caller = 0x581a73) {
  const invocation = enter(0x26531f3, [request], {context:{ecx:scene}, returnAddress:ptr(caller)});
  applied.push([scene.value, invocation.nativeArgs[0].toInt32()]);
  leave(0x26531f3, invocation);
}
function NativeFunction(address, result, args, abi) {
  switch (ptr(address).value) {
    case 0x555e70: return () => ptr(0x30000);
    case 0x940510:
      assert.equal(abi, 'thiscall'); return () => state;
    case 0x5aff20:
      assert.equal(abi, 'stdcall'); return id => { assert.equal(id, 3); return scene; };
    case 0x26531f3:
      assert.equal(abi, 'thiscall'); return (target, requested) => {
        assert.equal(target.value, scene.value, 'Never invoke a destroyed/replaced scene');
        nativePause(requested, 0xcafe);
      };
    default: throw Error('Unexpected NativeFunction ' + ptr(address));
  }
}
const api = {ptr, NativeFunction, send:event => events.push(event),
  Process:{arch:'ia32', getModuleByName:() => ({base:ptr(0x400000)})},
  Interceptor:{attach(address, callbacks) {
    assert(!hooks.has(address.value)); hooks.set(address.value, callbacks);
    return {detach() { hooks.delete(address.value); }};
  }}
};
assert.throws(() => installNativeTutorialDialogueOwner({clientHash:'wrong', api}), /verified 85A/);
assert.equal(hooks.size, 0);
const savedByte = memory.get(0x1377c80); write(0x1377c80, 0x90, 1);
assert.throws(() => installNativeTutorialDialogueOwner({clientHash:supportedClientSha256, api}), /Unsupported tutorial dialogue entry/);
assert.equal(hooks.size, 0, 'Check every entry before installing any hook');
write(0x1377c80, savedByte, 1);
const controller = installNativeTutorialDialogueOwner({clientHash:supportedClientSha256, api});
function show(factory = 0x1377c80, type = 6) {
  registryItems([dialog]);
  const caller = factory ? enter(factory) : null;
  enter(0x1233840, [type], {context:{ecx:ptr(dialog)}});
  write(dialog + 984, type);
  if (caller) leave(factory, caller);
}
function tick(address = 0x137c320) { leave(address, enter(address)); }
function close() {
  const call = enter(0x10cf460, [185]); registryItems([]); leave(0x10cf460, call);
}
function reset(address = 0x13767b0) { enter(address); }

// Video/native resume overlaps a still-active female tutorial dialogue.
nativePause(1); show();
assert.equal(applied.at(-1)[1], 1);
nativePause(0);
assert.equal(applied.at(-1)[1], 1, 'Video completion cannot unfreeze an active local tutorial dialogue');
close();
assert.equal(applied.at(-1)[1], 0, 'Closing the dialogue restores the actual pending native resume');
assert(events.some(event => event.event === 'tutorial-dialogue-native-resume-deferred'));

// Reused UI memory and non-tutorial type6 dialogs cannot acquire ownership.
const beforeUnrelated = applied.length;
show(null); tick();
assert.equal(applied.length, beforeUnrelated);
close();
// Both ordinary all-class and common reward factories use the same policy.
for (const factory of [0x1377b90, 0x1377900]) {
  nativePause(0); show(factory); assert.equal(applied.at(-1)[1], 1);
  close(); assert.equal(applied.at(-1)[1], 0);
}

// If another real native owner still requests pause, dialogue close preserves it.
nativePause(0); show(); nativePause(1, 0x4e68d3); close();
assert.equal(applied.at(-1)[1], 1);
nativePause(0);

// Type changes and UI destruction are detected from registry membership.
show(); enter(0x1233840, [5], {context:{ecx:ptr(dialog)}}); write(dialog + 984, 5); tick();
assert.equal(applied.at(-1)[1], 0);
show(); registryItems([]);
for (let i = 0; i < 4; i++) memory.delete(dialog + 984 + i);
tick(); assert.equal(applied.at(-1)[1], 0, 'A freed dialog is never dereferenced after registry removal');

// Reset and selecting another character release only this overlay and clear
// stale object addresses, including when the allocator reuses the same UI.
for (const resetAddress of [0x13767b0, 0x55e2f0]) {
  nativePause(0); show(); reset(resetAddress);
  assert.equal(applied.at(-1)[1], 0);
  const count = applied.length; tick(); assert.equal(applied.length, count);
  close();
}

// A replaced scene/actor must never be resumed through a stale pointer.
nativePause(0); show();
const countBeforeSceneChange = applied.length;
scene = ptr(0x41000); actor = ptr(0x51000); write(0x1f0cd30, actor.value); registryItems([]); tick();
assert.equal(applied.length, countBeforeSceneChange);
nativePause(0); show();
const countBeforeUnload = applied.length;
state = 2; tick(); assert.equal(applied.length, countBeforeUnload);
reset(); state = 3; close();

// Installation/disposal cannot leave callbacks that reacquire a future UI.
controller.dispose(); assert.equal(hooks.size, 0);
console.log('PASS native tutorial dialogue ownership, overlapping pause, lifecycle and build guards');
