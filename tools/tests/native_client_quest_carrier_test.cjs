// Execute the production Frida callback with bounded pointer mocks. This
// verifies carrier selection and call-through, not the game's encryption.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '..', 'native_client_compat.py'), 'utf8');
const match = source.match(/SCRIPT = r'''([\s\S]*?)'''/);
assert(match, 'production Frida SCRIPT exists');
const script = match[1];
const guard = script.slice(0, script.indexOf("check('0x13de5c0'"));
const begin = script.indexOf("check('0x13df0b0'");
const end = script.indexOf('// The original command registry', begin);
assert(begin >= 0 && end > begin, 'ordinary production wrapper region exists');
const wrapper = script.slice(begin, end);
const expectedEntry = [0x55,0x8b,0xec,0x6a,0xff,0x68,0x60,0xd0,0x81,0x01,0x64,0xa1];

function initialize(commandLine = 'DNF.exe 1?127.0.0.1?7001?isolated', arch = 'ia32', imageBase = 0x400000, nativeServerDproto = false) {
  const memory = new Map();
  const events = [], forwarded = [];
  let callback;
  class Pointer {
    constructor(address) { this.address = Number(address); }
    add(offset) { return new Pointer(this.address + offset); }
    equals(other) { return this.address === other.address; }
    isNull() { return this.address === 0; }
    toUInt32() { return this.address >>> 0; }
    readU8() { if (!memory.has(this.address)) throw Error('unmapped'); return memory.get(this.address); }
    readU16() { return this.readU8() | this.add(1).readU8() << 8; }
    readPointer() { let value = 0; for (let i = 0; i < 4; i++) value += this.add(i).readU8() * 2 ** (8*i); return new Pointer(value); }
    readByteArray(size) { return Uint8Array.from({length:size}, (_,i) => this.add(i).readU8()).buffer; }
    readUtf16String() { return commandLine; }
  }
  const ptr = value => value instanceof Pointer ? value : new Pointer(typeof value === 'string' ? Number(value) : value);
  const store = (address, bytes) => bytes.forEach((value,index) => memory.set(address + index, value));
  const writePointer = (address,value) => store(address, Array.from({length:4}, (_,i) => value >>> (8*i) & 255));
  store(0x13df0b0, expectedEntry); writePointer(0x1f440bc, 0x200000);
  function NativeCallback(fn, result, args, abi) {
    assert.equal(result,'int'); assert.equal(abi,'thiscall');
    assert.deepEqual(Array.from(args),['pointer','pointer','uint32','uint32','pointer']);
    return fn;
  }
  function NativeFunction(address, result, args, abi) {
    if (ptr(address).address === 0x777000) return () => ptr(0x778000);
    assert.equal(ptr(address).address,0x777100); assert.equal(abi,'thiscall');
    return (...values) => { forwarded.push(values); return 91; };
  }
  const context = {
    ptr, Uint8Array, Process: {arch, getModuleByName(name) {
      return {base:ptr(imageBase),getExportByName(symbol) {
        assert.equal(name,'kernel32.dll'); assert.equal(symbol,'GetCommandLineW'); return ptr(0x777000);
      }};
    }},
    NativeCallback, NativeFunction, nativeServerDproto,
    Interceptor: {replaceFast(address, fn) { assert.equal(ptr(address).address,0x13df0b0); callback = fn; return ptr(0x777100); }},
    send(event) { events.push(event); }
  };
  vm.runInNewContext(guard + '\n' + wrapper,context,{timeout:1000});
  if (nativeServerDproto) {
    assert.equal(callback, undefined, 'the SDK-backed server uses the original client transport');
    return;
  }
  assert.equal(typeof callback,'function');
  function run(id, body, overrides={}) {
    const header = Buffer.alloc(13); header[0] = overrides.packetClass ?? 1; header.writeUInt16LE(id,1);
    // Keep header length unset as the real staging writer does. Carrier
    // selection receives the actual total length as a separate argument.
    const data = Buffer.concat([header,Buffer.from(body)]);
    const base = 0x300000, output = 0x400000;
    store(base,Array.from(data)); writePointer(output,overrides.outputValue ?? 0);
    const arguments_ = [ptr(overrides.owner ?? 0x200000),ptr(overrides.packetNull ? 0 : base),overrides.length ?? data.length,overrides.sequence ?? 0xf123,ptr(overrides.outputNull ? 0 : output)];
    const before = Buffer.from(data), oldCount = forwarded.length, eventCount = events.length;
    const result = callback(...arguments_);
    assert.deepEqual(Buffer.from(arguments_[1].isNull() ? before : new Uint8Array(ptr(base).readByteArray(data.length))),before,'callback never writes packet bytes');
    assert.equal(ptr(output).readPointer().address,overrides.outputValue ?? 0,'callback does not install an output packet');
    return {result,forwarded:forwarded.slice(oldCount),events:events.slice(eventCount),arguments_};
  }
  return {run};
}

const h=initialize();
initialize(undefined, undefined, undefined, true);
for (const [id,body] of [[42,[]],[33,[33,0,0xF8,0x03,0]],[33,[33,0,0x1A,0x12,0]],[34,[34,0,0xF8,0x03,255,255,1,0]]]) {
  const result=h.run(id,body);
  assert.equal(result.result,0); assert.equal(result.forwarded.length,0);
  assert.equal(result.events.length,1); assert.equal(result.events[0].id,id);
  assert.equal(result.events[0].sequence,0xf123,'existing sequence passes unchanged');
}
const quest=[33,0,0xF8,0x03,0];
for (const [id,body,options] of [
  [31,[31,0,0xF8,0x03],{}], [32,[32,0,0xF8,0x03],{}], [743,[0,0,0,0],{}],
  [33,quest,{owner:0x200004}], [33,quest,{packetClass:0}], [33,quest,{outputValue:0x510000}],
  [33,quest,{packetNull:true}], [33,quest,{outputNull:true}], [33,quest,{length:17}], [33,quest,{length:19}],
  [33,[34,0,0xF8,0x03,0],{}], [33,[33,0,0xF8,0x03,1],{}], [33,[33,0,0xF8,0x03,16,1],{}],
  [34,[33,0,0xF8,0x03,255,255,1,0],{}], [34,[34,0,0xF8,0x03,255,255,1],{}],
  [42,[0],{}]
]) {
  const result=h.run(id,body,options);
  assert.equal(result.result,91); assert.equal(result.events.length,0);
  assert.equal(result.forwarded.length,1,'unreviewed packets call original wrapper once');
  assert.deepEqual(result.forwarded[0],result.arguments_,'all original wrapper arguments preserved');
}
assert.throws(()=>initialize('DNF.exe 1?198.51.100.2?7001?isolated'),/non-loopback/);
assert.throws(()=>initialize(undefined,'x64'),/module layout/);
assert.throws(()=>initialize(undefined,'ia32',0x500000),/module layout/);
console.log('PASS production native local quest carrier guards, real CMD33/34 shapes, CMD42 parity, byte/sequence preservation and exact original-wrapper fallthrough');
