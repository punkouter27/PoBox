// Emscripten 4.x compatibility shim for com.unity.dt.app-ui's precompiled libAppUITextMateLib.a
// (built against Emscripten 3.x embind/emval, which imports _emval_take_value and _emval_as).
mergeInto(LibraryManager.library, {
    _emval_take_value__deps: ['$Emval', '$requireRegisteredType'],
    _emval_take_value: function (type, arg) {
        type = requireRegisteredType(type, '_emval_take_value');
        var v = type.readValueFromPointer(arg);
        return Emval.toHandle(v);
    },
    _emval_as__deps: ['$Emval', '$requireRegisteredType'],
    _emval_as: function (handle, returnType, destructorsRef) {
        handle = Emval.toValue(handle);
        returnType = requireRegisteredType(returnType, 'emval::as');
        var destructors = [];
        var rd = Emval.toHandle(destructors);
        HEAPU32[destructorsRef >> 2] = rd;
        return returnType.toWireType(destructors, handle);
    }
});
