mergeInto(LibraryManager.library, {
    PoBoxWebNav_SetMatch: function (stagePtr, redPtr, bluePtr, clockPtr) {
        if (typeof window === "undefined" || typeof window.poSetNavMatch !== "function") return;
        try {
            window.poSetNavMatch(
                UTF8ToString(stagePtr),
                UTF8ToString(redPtr),
                UTF8ToString(bluePtr),
                UTF8ToString(clockPtr)
            );
        } catch (e) {}
    }
});
