// The sound of the game: seven recordings, each played through one low-pass, the water, and a limiter. The water narrows on the last breath
// and opens again when air returns. Nothing is fetched or made at load. The first unlock() makes the context and fetches the clips.
(() => {
    const key = "lastbreath.sound";
    const rate = 44100;
    // Where the water rests and where it narrows to on the last breath, in Hz. The recordings are the sound the player should hear, so the
    // water at rest is above all of it.
    const clear = 20000;
    const narrow = 800;
    // Taken off every cue before the limiter, so that a richer tier does not start at its knee. The clips are close to full scale as recorded.
    const headroom = 10 ** (-4 / 20);
    const clips = ["dive", "crate", "coin", "breath", "tank", "surface", "find"];

    // What each cue plays: a clip, its rate (below 1 is lower and longer) and its gain in dB against the clip as recorded. `cut` ends it that
    // many seconds in under a short fade, and `muffle` narrows the water. A cue with tiers has a row for each, and the first is what an
    // unknown tier gets. A row without a clip is silent. The heavier tiers are lower and louder, never higher. Every play varies a little
    // on top of this.
    const cues = {
        dive: { clip: "dive", db: -2 },
        crate: { low: { clip: "crate" }, mid: { clip: "crate", rate: 0.92, db: 1.5 }, high: { clip: "crate", rate: 0.84, db: 3 } },
        coin: { mini: { clip: "coin" }, minor: { clip: "coin", rate: 0.92, db: 1.5 }, major: { clip: "coin", rate: 0.84, db: 3 } },
        breath: { clip: "breath", db: -3 },
        lastBreath: { clip: "breath", db: -3, muffle: true },
        tank: { clip: "tank" },
        // A crate let go: the crate clip a little higher and lighter. No other clip is a thing dropped.
        jettison: { clip: "crate", rate: 1.1, db: -4 },
        find: { clip: "find" },
        // Over the bet is the big surface cut off after its rise and the break, without the long tail, and quieter. Breath would have been the
        // other choice, but then a win would sound like air being spent.
        surface: { nothing: {}, under: {}, over: { clip: "surface", db: -6, cut: 1.4 }, big: { clip: "surface", db: -1.5 } },
        goal: { clip: "surface" },
    };

    // Crates, coins and tanks that land in one spin come one after another and not as one stacked thump.
    const landings = ["crate", "coin", "tank"];

    let context = null;
    let live = null;
    let muted;
    let level = 1;
    // The resume() in flight, and the cues that were asked for before the last stop().
    let waking = null;
    let epoch = 0;
    const decoded = new Map();

    // Storage can throw (blocked cookies, private windows), so the setting then lasts only as long as the page.
    const read = () => { try { return localStorage.getItem(key); } catch { return null; } };
    const write = (value) => { try { localStorage.setItem(key, value); } catch { } };
    const isMuted = () => (muted ??= read() === "off");

    const pick = (name, tier) => {
        const cue = cues[name];
        if (!cue || cue.clip) return cue;
        return cue[tier] ?? Object.values(cue)[0];
    };

    // Fetches and decodes a clip once. One that fails is forgotten, so the next unlock() tries it again, and the cue that wanted it is dropped.
    const clip = (ctx, name) => {
        if (!decoded.has(name)) {
            decoded.set(name, fetch(`sound/${name}.mp3`)
                .then((response) => (response.ok ? response.arrayBuffer() : Promise.reject()))
                .then((bytes) => ctx.decodeAudioData(bytes))
                .catch(() => { decoded.delete(name); return null; }));
        }
        return decoded.get(name);
    };

    const within = (promise, ms) => Promise.race([promise, new Promise((resolve) => setTimeout(resolve, ms))]);

    // The limiter is a fixed curve: it passes the signal untouched up to -3 dBFS and above that bends it smoothly towards full scale, over
    // inputs up to +6 dBFS. A cue on its own stays under it, so it only acts when cues pile up. I tried a DynamicsCompressorNode first, but it
    // starts every context with its gain held down and squashed the first cue in a new context by about 11 dB.
    const knee = 10 ** (-3 / 20);
    const limit = (x) => (Math.abs(x) <= knee ? x : Math.sign(x) * (knee + (1 - knee) * Math.tanh((Math.abs(x) - knee) / (1 - knee))));

    // The water, the level and the limiter. The curve covers -2 to 2, so the signal is halved on its way in. A low-pass takes its Q in dB,
    // and -3 dB leaves no peak at the cutoff.
    function bus(ctx, gain) {
        const water = new BiquadFilterNode(ctx, { type: "lowpass", frequency: clear, Q: -3 });
        const master = new GainNode(ctx, { gain });
        const curve = new Float32Array(4097).map((_, i) => limit((4 * i) / 4096 - 2));
        water.connect(master).connect(new GainNode(ctx, { gain: 0.5 * headroom })).connect(new WaveShaperNode(ctx, { curve })).connect(ctx.destination);
        return { ctx, water, master, voices: new Set() };
    }

    // Glides the water through [seconds after t, Hz] steps from wherever it is now, which live is where the last cue left it.
    function glideWater(param, t, steps) {
        param.cancelScheduledValues(t);
        param.setValueAtTime(param.value, t);
        for (const [at, f] of steps) param.exponentialRampToValueAtTime(f, t + at);
    }

    // Plays a decoded clip from `delay` seconds from now. Every play varies in rate by 4 percent and in gain by 1.5 dB either way, and
    // `vary: 0` takes that away for a test.
    function start(target, name, cue, buffer, { delay = 0, vary = 1 } = {}) {
        const { ctx } = target;
        const wander = (spread) => 1 + vary * spread * (2 * Math.random() - 1);
        let t = ctx.currentTime + 0.01 + delay;
        if (landings.includes(name)) t = target.landed = Math.max(t, (target.landed ?? -1) + 0.05 + 0.05 * Math.random());

        const source = new AudioBufferSourceNode(ctx, { buffer, playbackRate: (cue.rate ?? 1) * wander(0.04) });
        const volume = 10 ** ((cue.db ?? 0) / 20) * 10 ** ((vary * 1.5 * (2 * Math.random() - 1)) / 20);
        const gain = new GainNode(ctx, { gain: volume });
        source.connect(gain).connect(target.water);
        const voice = { source, gain };
        target.voices.add(voice);
        source.onended = () => target.voices.delete(voice);
        source.start(t);
        if (cue.cut) {
            gain.gain.setValueAtTime(volume, t + cue.cut - 0.3);
            gain.gain.linearRampToValueAtTime(0, t + cue.cut);
            source.stop(t + cue.cut);
        }
        if (cue.muffle) glideWater(target.water.frequency, t, [[1.1, narrow]]);
    }

    // A hidden page makes no sound, so the context sleeps until the page is seen again.
    const wake = () => {
        if (document.hidden) {
            waking = null;
            context.suspend().catch(() => { });
            return;
        }
        waking = context.resume().catch(() => { });
    };

    // Makes or wakes the context and starts fetching the clips. Call it from a user gesture; browsers keep a context made without one silent.
    // It does nothing while muted, so a player who has turned the sound off downloads nothing. It returns nothing, because a blocked context
    // may never finish resuming and a caller that awaited it would wait for ever.
    function unlock() {
        if (isMuted()) return;
        if (!context) {
            if (!window.AudioContext) return;
            try { context = new AudioContext({ latencyHint: "interactive" }); } catch { return; }
            live = bus(context, level);
            document.addEventListener("visibilitychange", wake);
        }
        wake();
        for (const name of clips) clip(context, name);
    }

    window.lastBreathSound = {
        cues: Object.fromEntries(Object.entries(cues).map(([name, cue]) => [name, cue.clip ? [] : Object.keys(cue)])),
        unlock,
        isMuted,

        // Plays nothing until a gesture has unlocked the context, while muted, or while the browser keeps the context from running. `delay` is
        // in seconds. It never throws.
        play(name, options = {}) {
            if (!context && navigator.userActivation?.isActive) unlock();
            const cue = pick(name, options.tier);
            if (!live || isMuted() || !cue?.clip) return;
            const asked = epoch;
            // A cue asked for before its clip is decoded, or while a context wakes (Firefox and Safari start one suspended), waits for it, but
            // for a second at most: a clip or a context that does not come never plays a pile of old cues at once.
            within(Promise.all([clip(context, cue.clip), context.state === "running" ? null : waking]), 1000)
                .then(([buffer] = []) => {
                    if (buffer && asked === epoch && !isMuted() && context.state === "running") start(live, name, cue, buffer, options);
                })
                .catch(() => { });
        },

        // Drops the cues that are waiting or scheduled, and fades out the ones that are sounding. A skipped round calls it, so that the spins
        // it skips do not come out as a burst.
        stop() {
            epoch++;
            if (!live) return;
            const t = context.currentTime;
            for (const { source, gain } of live.voices) {
                gain.gain.cancelScheduledValues(t);
                gain.gain.setTargetAtTime(0, t, 0.01);
                source.stop(t + 0.06);
            }
        },

        setMuted(value) {
            muted = Boolean(value);
            write(muted ? "off" : "on");
            if (live) live.master.gain.setTargetAtTime(muted ? 0 : level, context.currentTime, 0.03);
        },

        setLevel(value) {
            level = Math.min(1, Math.max(0, Number(value) || 0));
            if (live && !isMuted()) live.master.gain.setTargetAtTime(level, context.currentTime, 0.03);
        },

        // Opens the water again after the last breath, when air comes back or the round is left.
        releaseMuffle() {
            if (live) glideWater(live.water.frequency, context.currentTime, [[0.5, clear]]);
        },

        // Renders cues offline at 44.1 kHz for the tests: a list of { name, tier, at }, with `at` in seconds. There is no variation, so a
        // test gets the same gains every time.
        async render(list, seconds = 4) {
            if (!window.OfflineAudioContext) return new Float32Array(0);
            const ctx = new OfflineAudioContext(1, Math.ceil(seconds * rate), rate);
            const target = bus(ctx, level);
            for (const { name, tier, at = 0 } of list) {
                const cue = pick(name, tier);
                const buffer = cue?.clip ? await clip(ctx, cue.clip) : null;
                if (buffer) start(target, name, cue, buffer, { delay: at, vary: 0 });
            }
            return (await ctx.startRendering()).getChannelData(0);
        },
    };
})();
