/* The supported EXE's local tutorial UI185 uses type 6, which never sends
 * CMD191. A video may nevertheless send CMD191(type1,resume) while that UI
 * remains open. ScenePause is one boolean, not a reference-counted owner.
 *
 * Install only after native_client_compat.py has verified the on-disk hash and
 * loopback command line. No actor/timer/skill fields are written here: retain
 * the original ScenePause entry, object traversal and encrypted timer owner.
 */
(function (root) {
  'use strict';
  const supportedClientSha256 = '378c3d66ee380e8e662e8c75f4cc87bb3a9e1457010b672cd517d95b1bb64077';

  function installNativeTutorialDialogueOwner(options) {
    if (!options || options.clientHash !== supportedClientSha256)
      throw Error('Tutorial dialogue owner requires the verified 85A client hash');
    const api = options.api || root;
    const {ptr, NativeFunction, Interceptor, Process, send} = api;
    if (Process.arch !== 'ia32' || Process.getModuleByName('DNF.exe').base.toUInt32() !== 0x400000)
      throw Error('Unsupported tutorial dialogue owner layout');
    const signatures = {
      '0x26531f3':'683471a2e7515253',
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
    };
    for (const [address, hex] of Object.entries(signatures)) {
      const expected = hex.match(/../g).map(value => parseInt(value, 16));
      const actual = new Uint8Array(ptr(address).readByteArray(expected.length));
      if (expected.some((value, i) => actual[i] !== value))
        throw Error('Unsupported tutorial dialogue entry ' + address);
    }

    // 5AFF20's real ABI is stdcall(sceneId), despite older bad pseudocode.
    const getScene = new NativeFunction(ptr('0x5aff20'), 'pointer', ['int'], 'stdcall');
    const getGame = new NativeFunction(ptr('0x555e70'), 'pointer', []);
    const getGameState = new NativeFunction(ptr('0x940510'), 'int', ['pointer'], 'thiscall');
    const scenePause = new NativeFunction(ptr('0x26531f3'), 'void', ['pointer', 'int'], 'thiscall');
    const localDialogs = new Set(), factoryDepth = new Map(), nativeRequests = new Map();
    let owner = null, applying = false, lastProtected = '', lastError = '';
    const listeners = [];
    const attach = (address, callbacks) => listeners.push(Interceptor.attach(ptr(address), callbacks));
    const same = (a, b) => a.toUInt32() === b.toUInt32();

    function context() {
      const game = getGame();
      if (game.isNull() || getGameState(game) !== 3) return null;
      const actor = ptr('0x1f0cd30').readPointer(), scene = getScene(3);
      if (actor.isNull() || scene.isNull()) return null;
      const ui = ptr('0x1e9c5bc').readPointer();
      if (ui.isNull()) return null;
      // 10CD420: UI manager's vector at 4*(5*185+54), begin/end.
      const begin = ui.add(3916).readPointer(), end = ui.add(3920).readPointer();
      const bytes = end.sub(begin).toInt32();
      if (bytes < 0 || bytes % 4 || bytes > 1024)
        throw Error('Invalid native UI185 registry');
      let dialog = null;
      const present = new Set();
      for (let at = 0; at < bytes; at += 4) {
        const item = begin.add(at).readPointer();
        present.add(item.toString());
        // Dereference only entries still present in the live registry; a
        // destroyed UI's old address in localDialogs is never dereferenced.
        if (!item.isNull() && localDialogs.has(item.toString()) && item.add(984).readS32() === 6)
          dialog = item;
      }
      for (const item of localDialogs) if (!present.has(item)) localDialogs.delete(item);
      return {actor, scene, dialog};
    }

    function reportError(error) {
      const reason = String(error);
      if (lastError !== reason) { lastError = reason; send({event:'tutorial-dialogue-owner-error', reason}); }
    }
    function apply(scene, state) {
      applying = true;
      try { scenePause(scene, state); }
      finally { applying = false; }
    }
    function release(current, reason) {
      const previous = owner;
      owner = null;
      lastProtected = '';
      if (!previous) return;
      const nativeState = nativeRequests.get(previous.scene.toString());
      // A replaced/destroyed scene or actor belongs to the native unload
      // lifecycle. Do not call through a stale pointer or resume the new one.
      if (current && same(current.scene, previous.scene) && same(current.actor, previous.actor)
          && nativeState !== undefined)
        apply(previous.scene, nativeState);
      send({event:'tutorial-dialogue-owner-released', reason, scene:previous.scene.toString(), nativeState});
    }
    function reconcile(reason) {
      try {
        const current = context();
        if (!current || !current.dialog) { release(current, reason); return; }
        if (owner && (!same(owner.scene, current.scene) || !same(owner.actor, current.actor)))
          release(current, 'scene-or-character-changed');
        if (!owner) {
          // All original first-tutorial paths call ScenePause before showing
          // these dialogs. If that evidence is absent, do not invent a state
          // to restore when this overlay eventually closes.
          if (!nativeRequests.has(current.scene.toString())) return;
          owner = current;
          apply(current.scene, 1);
          send({event:'tutorial-dialogue-owner-acquired', scene:current.scene.toString(),
            actor:current.actor.toString(), dialog:current.dialog.toString()});
        } else owner.dialog = current.dialog;
      } catch (error) { owner = null; reportError(error); }
    }
    function reset(reason) {
      try { release(context(), reason); }
      catch (error) { owner = null; reportError(error); }
      localDialogs.clear(); factoryDepth.clear(); nativeRequests.clear();
    }

    attach('0x26531f3', {
      onEnter(args) {
        if (applying) return;
        const scene = this.context.ecx, requested = args[0].toInt32();
        nativeRequests.set(scene.toString(), requested);
        if (!owner || !same(scene, owner.scene)) return;
        try {
          const current = context();
          if (!current || !current.dialog || !same(current.scene, scene) || !same(current.actor, owner.actor)) {
            // This original call now applies the native requested state.
            owner = null; lastProtected = ''; return;
          }
          if (requested === 0) {
            args[0] = ptr(1);
            const signature = scene + ':' + this.returnAddress;
            if (signature !== lastProtected) {
              lastProtected = signature;
              send({event:'tutorial-dialogue-native-resume-deferred', scene:scene.toString(),
                caller:this.returnAddress.toString(), dialog:current.dialog.toString()});
            }
          }
        } catch (error) { owner = null; reportError(error); }
      }
    });
    for (const address of ['0x1377b90', '0x1377c80', '0x1377900']) {
      attach(address, {
        onEnter() { factoryDepth.set(this.threadId, (factoryDepth.get(this.threadId) || 0) + 1); },
        onLeave() {
          const depth = (factoryDepth.get(this.threadId) || 1) - 1;
          if (depth) factoryDepth.set(this.threadId, depth); else factoryDepth.delete(this.threadId);
          reconcile('dialogue-created');
        }
      });
    }
    attach('0x1233840', {
      onEnter(args) {
        const item = this.context.ecx.toString(), type = args[0].toInt32();
        if (type === 6 && factoryDepth.has(this.threadId)) localDialogs.add(item);
        else if (type !== 6) localDialogs.delete(item);
      }
    });
    for (const address of ['0x137a170', '0x137c320', '0x137aef0'])
      attach(address, {onLeave() { reconcile('tutorial-tick'); }});
    attach('0x10cf460', {
      onEnter(args) { this.tutorialUi = [185, 511].includes(args[0].toInt32()); },
      onLeave() { if (this.tutorialUi) reconcile('ui-closed-or-destroyed'); }
    });
    for (const address of ['0x13767b0', '0x55e2f0'])
      attach(address, {onEnter() { reset('tutorial-or-character-reset'); }});
    return {dispose() { reset('disposed'); for (const listener of listeners) listener.detach(); }};
  }

  if (typeof module !== 'undefined' && module.exports)
    module.exports = {installNativeTutorialDialogueOwner, supportedClientSha256};
  else root.installNativeTutorialDialogueOwner = installNativeTutorialDialogueOwner;
})(globalThis);
