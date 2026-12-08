mergeInto(LibraryManager.library, {
    HcgfStorageCall: function (hostKind, operation, keyPointer, valuePointer) {
        var result;
        try {
            var host = hostKind === 0 && typeof wx !== 'undefined' ? wx : (hostKind === 1 && typeof tt !== 'undefined' ? tt : null);
            if (!host || !host.getStorageInfoSync || !host.getStorageSync || !host.setStorageSync || !host.removeStorageSync) {
                result = { status: -1 };
            } else {
                var key = UTF8ToString(keyPointer);
                if (operation === 0 || operation === 3 || operation === 4) {
                    var info = host.getStorageInfoSync();
                    if (!info || !Array.isArray(info.keys)) throw new Error('Storage key inventory unavailable');
                    if (info.keys.indexOf(key) < 0) result = { status: 1 };
                    else if (operation === 4) result = { status: 0 };
                    else {
                        var stored = host.getStorageSync(key);
                        // Legacy SDK integer preferences are native numbers. Snapshot/string
                        // reads remain strict so corrupt structured records cannot be coerced.
                        if (operation === 3 && typeof stored === 'number' &&
                            Number.isInteger(stored) && stored >= -2147483648 && stored <= 2147483647)
                            stored = String(stored);
                        if (typeof stored !== 'string') throw new Error('Stored record is not a string');
                        result = { status: 0, value: stored };
                    }
                } else if (operation === 1) {
                    host.setStorageSync(key, UTF8ToString(valuePointer));
                    result = { status: 0 };
                } else if (operation === 2) {
                    host.removeStorageSync(key);
                    result = { status: 0 };
                } else {
                    result = { status: -1 };
                }
            }
        } catch (error) {
            // Do not turn host failure into a default value or successful write.
            result = { status: -2 };
        }
        var json = JSON.stringify(result);
        var size = lengthBytesUTF8(json) + 1;
        var buffer = _malloc(size);
        stringToUTF8(json, buffer, size);
        return buffer;
    }
});
