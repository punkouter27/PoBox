mergeInto(LibraryManager.library, {
    PoBoxGranular_Update: function (crowdLevel, ropeStrain, timeStretch, impactBurst, whooshBurst, muted) {
        try {
            var g = window.__poboxGranular;
            if (muted) {
                if (g && g.master) g.master.gain.setTargetAtTime(0.0, g.ctx.currentTime, 0.04);
                return;
            }
            if (!g) {
                var AudioCtx = window.AudioContext || window.webkitAudioContext;
                if (!AudioCtx) return;
                var ctx = new AudioCtx();
                // Create 2 s filtered pink/brown noise buffer for zero-GC WebGL granular ambience.
                var sr = ctx.sampleRate || 48000;
                var len = sr * 2;
                var buf = ctx.createBuffer(1, len, sr);
                var ch = buf.getChannelData(0);
                var b0 = 0, b1 = 0, b2 = 0;
                for (var i = 0; i < len; i++) {
                    var w = Math.random() * 2 - 1;
                    b0 = 0.997 * b0 + w * 0.029;
                    b1 = 0.985 * b1 + w * 0.032;
                    b2 = 0.950 * b2 + w * 0.048;
                    ch[i] = Math.max(-1, Math.min(1, (b0 + b1 + b2 + w * 0.015) * 1.6));
                }
                var src = ctx.createBufferSource();
                src.buffer = buf;
                src.loop = true;

                var bp = ctx.createBiquadFilter();
                bp.type = "bandpass";
                bp.frequency.value = 420;
                bp.Q.value = 1.2;

                var master = ctx.createGain();
                master.gain.value = 0.0;

                src.connect(bp);
                bp.connect(master);
                master.connect(ctx.destination);
                src.start();

                window.__poboxGranular = g = { ctx: ctx, src: src, bp: bp, master: master };
            }
            if (g.ctx.state === "suspended") {
                g.ctx.resume().catch(function () {});
            }
            var now = g.ctx.currentTime;
            var level = Math.min(0.24, crowdLevel * 0.14 + ropeStrain * 0.06 + impactBurst * 0.10 + whooshBurst * 0.08);
            var rate = Math.max(0.45, Math.min(1.6, timeStretch < 0.99 ? 0.55 + 0.45 * timeStretch : 1.0 + (timeStretch - 1.0) * 0.12));
            var freq = 340 + crowdLevel * 280 + ropeStrain * 420 + whooshBurst * 650;
            g.src.playbackRate.setTargetAtTime(rate, now, 0.05);
            g.bp.frequency.setTargetAtTime(freq, now, 0.05);
            g.master.gain.setTargetAtTime(level, now, 0.05);
        } catch (e) {
            // Browser autoplay policy or unavailable AudioContext: fail silently.
        }
    }
});
