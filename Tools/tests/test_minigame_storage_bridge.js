// Host protocol checks; these do not replace exported WASM acceptance in both IDEs.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const source = fs.readFileSync('Packages/com.hcgf.framework/Runtime/Platform/Plugins/HcgfSyncStorage.jslib', 'utf8');
function environment(hostName, host) {
    let output;
    const context = { LibraryManager: { library: {} }, mergeInto: Object.assign,
        UTF8ToString: value => value, lengthBytesUTF8: value => Buffer.byteLength(value),
        _malloc: () => 1, stringToUTF8: value => { output = value; } };
    if (hostName) context[hostName] = host;
    vm.runInNewContext(source, context);
    return (op, key, value = '') => {
        context.LibraryManager.library.HcgfStorageCall(hostName === 'wx' ? 0 : hostName === 'tt' ? 1 : -1, op, key, value);
        return JSON.parse(output);
    };
}
for (const name of ['wx', 'tt']) {
    const values = new Map();
    let fault = '';
    const host = {
        getStorageInfoSync() { if (fault === 'read') throw Error('unavailable'); return { keys: [...values.keys()] }; },
        getStorageSync: key => values.get(key),
        setStorageSync(key, value) { values.set(key, value); if (fault === 'write') throw Error('ambiguous'); },
        removeStorageSync: key => values.delete(key)
    };
    const call = environment(name, host);
    assert.deepEqual(call(0, 'a'), { status: 1 });
    assert.deepEqual(call(1, 'a', ''), { status: 0 });
    assert.deepEqual(call(0, 'a'), { status: 0, value: '' });
    call(1, 'a', '中文|\\');
    assert.equal(call(0, 'a').value, '中文|\\');
    fault = 'write';
    assert.equal(call(1, 'a', 'candidate').status, -2);
    assert.equal(values.get('a'), 'candidate'); // Must not report NotCommitted or success after ambiguous host failure.
    fault = 'read';
    assert.equal(call(0, 'a').status, -2); // Cannot become a new player.
    fault = '';
    assert.equal(call(2, 'a').status, 0);
    assert.equal(call(0, 'a').status, 1);
    values.set('a', { unexpected: true });
    assert.equal(call(0, 'a').status, -2);
    values.set('a', undefined);
    assert.equal(call(0, 'a').status, -2);
    for (const value of [0, 1, -2147483648, 2147483647]) {
        values.set('a', value);
        assert.deepEqual(call(3, 'a'), { status: 0, value: String(value) });
        assert.deepEqual(call(4, 'a'), { status: 0 });
        assert.equal(call(0, 'a').status, -2);
    }
    for (const value of [1.5, NaN, Infinity, 2147483648, {}, undefined]) {
        values.set('a', value);
        assert.equal(call(3, 'a').status, -2);
    }
    values.delete('a');
    assert.deepEqual(call(3, 'a'), { status: 1 });
    assert.deepEqual(call(4, 'a'), { status: 1 });
}
assert.equal(environment()(1, 'a', 'x').status, -1);
console.log('Mini-game storage bridge protocol checks passed for wx and tt.');
