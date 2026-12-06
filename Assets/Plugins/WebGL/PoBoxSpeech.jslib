mergeInto(LibraryManager.library, {
    PoBoxSpeech_IsSupported: function () {
        return (typeof window !== "undefined" && "speechSynthesis" in window) ? 1 : 0;
    },
    PoBoxSpeech_Speak: function (textPtr, rate, pitch, volume) {
        if (typeof window === "undefined" || !("speechSynthesis" in window)) return;
        try {
            var text = UTF8ToString(textPtr);
            if (!text) return;
            window.speechSynthesis.cancel();
            var u = new SpeechSynthesisUtterance(text);
            u.rate = rate;
            u.pitch = pitch;
            u.volume = volume;
            window.speechSynthesis.speak(u);
        } catch (e) { /* browser autoplay lock */ }
    },
    PoBoxSpeech_Stop: function () {
        if (typeof window === "undefined" || !("speechSynthesis" in window)) return;
        try { window.speechSynthesis.cancel(); } catch (e) {}
    }
});
