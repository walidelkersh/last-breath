// The sound of the game. Every cue is built in Web Audio from noise, filters and damped resonances, and all of them play through one low-pass,
// the water: it narrows on the last breath and opens on a win. Nothing runs at load. The context is made on the first gesture, in unlock().
(() => {
    const key = "lastbreath.sound";
    const rate = 44100;
    // Where the water rests between cues, in Hz. Everything is heard through it.
    const clear = 2000;
    const tiers = { crate: ["low", "mid", "high"], coin: ["mini", "minor", "major"], surface: ["nothing", "under", "over", "big"] };

    let context = null;
    let live = null;
    let muted;
    let level = 1;
    // The resume() in flight, and when it was asked for.
    let waking = null;
    let wokenAt = 0;

    // Storage can throw (blocked cookies, private windows), so the setting then lasts only as long as the page.
    const read = () => { try { return localStorage.getItem(key); } catch { return null; } };
    const write = (value) => { try { localStorage.setItem(key, value); } catch { } };
    const isMuted = () => (muted ??= read() === "off");

    // Its own random source (mulberry32), apart from the game's, so that a seed in the options gives the same samples every time.
    const randomFrom = (seed) => () => {
        seed = (seed + 0x6d2b79f5) | 0;
        let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
        t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
        return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };

    // Four seconds of white noise for each sample rate, made once from a fixed seed. Each voice starts it at its own random place.
    const noises = {};
    const noiseFor = (ctx) => {
        if (!noises[ctx.sampleRate]) {
            const buffer = new AudioBuffer({ length: 4 * ctx.sampleRate, sampleRate: ctx.sampleRate });
            const samples = buffer.getChannelData(0);
            const next = randomFrom(1);
            for (let i = 0; i < samples.length; i++) samples[i] = 2 * next() - 1;
            noises[ctx.sampleRate] = buffer;
        }
        return noises[ctx.sampleRate];
    };

    // The limiter is a fixed curve: it passes the signal untouched up to -3 dBFS and above that bends it smoothly towards full scale, over
    // inputs up to +6 dBFS. No cue on its own reaches it, so it only acts when cues pile up. I tried a DynamicsCompressorNode first, but it
    // starts every context with its gain held down and squashed the first cue in a new context by about 11 dB.
    const knee = 10 ** (-3 / 20);
    const limit = (x) => (Math.abs(x) <= knee ? x : Math.sign(x) * (knee + (1 - knee) * Math.tanh((Math.abs(x) - knee) / (1 - knee))));

    // The water, the level and the limiter. The curve covers -2 to 2, so the signal is halved on its way in. A low-pass takes its Q in dB,
    // and -3 dB leaves no peak at the cutoff.
    function bus(ctx, gain) {
        const water = new BiquadFilterNode(ctx, { type: "lowpass", frequency: clear, Q: -3 });
        const master = new GainNode(ctx, { gain });
        const curve = new Float32Array(4097).map((_, i) => limit((4 * i) / 4096 - 2));
        water.connect(master).connect(new GainNode(ctx, { gain: 0.5 })).connect(new WaveShaperNode(ctx, { curve })).connect(ctx.destination);
        return { ctx, water, master };
    }

    // Glides the water through [seconds after t, Hz] steps from wherever it is now, which live is where the last cue left it.
    function glideWater(param, t, steps) {
        param.cancelScheduledValues(t);
        param.setValueAtTime(param.value, t);
        for (const [at, f] of steps) param.exponentialRampToValueAtTime(f, t + at);
    }

    // An envelope from silence through [seconds after t, level] points, each reached in a straight line, or by an exponential fall when the
    // point is marked true. Every envelope ends at 0, so no voice stops on a click.
    function shape(param, t, points) {
        param.setValueAtTime(0, t);
        for (const [at, value, falls] of points) {
            if (falls) param.exponentialRampToValueAtTime(value, t + at);
            else param.linearRampToValueAtTime(value, t + at);
        }
        return t + points[points.length - 1][0];
    }

    // A hit: a fast rise, an exponential fall to -60 dB at `length`, then 5 ms to silence.
    const strike = (peak, length, attack = 0.002) => [[attack, peak], [length, peak / 1000, true], [length + 0.005, 0]];

    // A damped resonance: a sine, or another wave, under an envelope, its pitch gliding from f to `to` over `glide` seconds.
    function tone(out, t, { f, to = f, glide = 0, wave = "sine", points }) {
        const osc = new OscillatorNode(out.ctx, { type: wave, frequency: f });
        if (to !== f) osc.frequency.setValueAtTime(f, t).exponentialRampToValueAtTime(to, t + glide);
        const amp = new GainNode(out.ctx, { gain: 0 });
        osc.connect(amp).connect(out.input);
        const end = shape(amp.gain, t, points);
        osc.start(t);
        osc.stop(end + 0.01);
        return end;
    }

    // Noise through one filter under an envelope. The filter can glide, and `flutter` shakes the level before the filter.
    function hiss(out, t, { type = "bandpass", f, to = f, glide = 0, q = 1, flutter, points }) {
        const { ctx } = out;
        const source = new AudioBufferSourceNode(ctx, { buffer: noiseFor(ctx), loop: true });
        const shake = new GainNode(ctx);
        const filter = new BiquadFilterNode(ctx, { type, frequency: f, Q: q });
        if (to !== f) filter.frequency.setValueAtTime(f, t).exponentialRampToValueAtTime(to, t + glide);
        const amp = new GainNode(ctx, { gain: 0 });
        source.connect(shake).connect(filter).connect(amp).connect(out.input);
        const end = shape(amp.gain, t, points);
        if (flutter) wobble(out, t, end, shake.gain, flutter);
        source.start(t, 3 * out.rnd());
        source.stop(end + 0.01);
        return end;
    }

    // Moves a gain by up to `depth` either way: with an oscillator `wave` whose rate glides to `to`, or by default with the noise slowed down
    // until it wanders about `rate` times a second, which sounds less like a tremolo.
    function wobble(out, t, end, param, { wave, rate, to = rate, depth }) {
        const { ctx } = out;
        const source = wave
            ? new OscillatorNode(ctx, { type: wave, frequency: rate })
            : new AudioBufferSourceNode(ctx, { buffer: noiseFor(ctx), loop: true, playbackRate: rate / ctx.sampleRate });
        if (wave && to !== rate) source.frequency.setValueAtTime(rate, t).linearRampToValueAtTime(to, end);
        source.connect(new GainNode(ctx, { gain: depth })).connect(param);
        if (wave) source.start(t);
        else source.start(t, 3 * out.rnd());
        source.stop(end + 0.01);
    }

    // A bubble rings at its Minnaert frequency, 3.26 / radius in metres, and its pitch rises 20 to 50 percent as it dies away. How fast it
    // dies follows van den Doel's fit for bubbles in water (2005), held to 30 to 80 ms.
    function bubble(out, t, radius, gain) {
        const f = 3.26 / radius;
        const decay = 0.043 * f + 0.0014 * f ** 1.5;
        const length = Math.min(0.08, Math.max(0.03, 6.9 / decay));
        return tone(out, t, { f, to: f * (1.2 + 0.3 * out.rnd()), glide: length, points: strike(gain, length, 0.001) });
    }

    // Bubbles over `span` seconds with radii from `small` to `large` mm, the small ones more common and louder bubbles larger. `grow` scales
    // the radius from the start of the stream to its end, so above 1 the stream falls in pitch. `when` bunches them in time, `fade` thins the level.
    function stream(out, t, { count, span, small, large, grow = 1, when = (u) => u, gain, fade = 0 }) {
        let end = t;
        for (let i = 0; i < count; i++) {
            const along = when(out.rnd());
            const mm = small * (large / small) ** (out.rnd() ** 1.6) * (1 + (grow - 1) * along);
            const loudness = gain * (mm / 3) * (0.5 + 0.5 * out.rnd()) * (1 - fade * along);
            end = Math.max(end, bubble(out, t + along * span, mm / 1000, loudness));
        }
        return end;
    }

    // Air let out through a regulator: a broad, low roar that flutters as it breaks up, with a few bubbles clear of it.
    function exhale(out, t, { length, f, rate, gain }) {
        const roar = hiss(out, t, { f, q: 0.9, flutter: { rate, depth: 0.6 }, points: [[0.2 * length, gain], [0.6 * length, 0.75 * gain], [length, 0]] });
        const chirps = stream(out, t + 0.1 * length, { count: Math.round(4 + 3 * length), span: 0.75 * length, small: 2, large: 5, gain: 0.5 * gain, fade: 0.5 });
        return Math.max(roar, chirps);
    }

    // A hull under load. A low resonance slides from `from` to `to` Hz and wanders slowly in pitch, and a creak of band-limited noise is
    // chopped 8 to 14 times a second, the stick and slip of plates working against each other. `points` are fractions of length and gain.
    function groan(out, t, { length, from = 45, to = 38, gain, points }) {
        const { ctx } = out;
        const osc = new OscillatorNode(ctx, { type: "sawtooth", frequency: from });
        osc.frequency.setValueAtTime(from, t).linearRampToValueAtTime(to, t + length);
        const drift = new OscillatorNode(ctx, { frequency: 0.3 + 0.3 * out.rnd() });
        drift.connect(new GainNode(ctx, { gain: 1.5 })).connect(osc.frequency);
        // A resonant low-pass near the third harmonic gives the hull its body, and the formant moves as the pitch slides.
        const body = new BiquadFilterNode(ctx, { type: "lowpass", frequency: 150, Q: 8 });
        const amp = new GainNode(ctx, { gain: 0 });
        osc.connect(body).connect(amp).connect(out.input);
        const end = shape(amp.gain, t, points.map(([at, value]) => [at * length, value * gain]));
        for (const node of [osc, drift]) {
            node.start(t);
            node.stop(end + 0.01);
        }
        // A falling sawtooth on the level makes each cycle a sudden slip that dies away.
        hiss(out, t + 0.1 * length, {
            f: 420, q: 3, flutter: { wave: "sawtooth", rate: 8, to: 14, depth: -0.9 },
            points: [[0.3 * length, 0.35 * gain], [0.6 * length, 0.25 * gain], [0.8 * length, 0]],
        });
        return end;
    }

    // Breaking the surface: the water opens to `top` Hz and holds there, a rush of bubbles goes up and the diver takes a breath.
    function surfacing(out, t, { top, hold, count, gain }) {
        glideWater(out.water, t, [[0.5, top], [0.5 + hold, top], [2 + 2 * hold, clear]]);
        const span = 0.3 + count / 50;
        const rush = stream(out, t, { count, span, small: 1, large: 4, grow: 0.8, when: (u) => u ** 1.5, gain, fade: 0.7 });
        const wash = hiss(out, t, { f: 700, q: 0.7, flutter: { rate: 25, depth: 0.8 }, points: [[0.05, 0.6 * gain], [span, 0]] });
        const gasp = hiss(out, t + 0.25 + 0.2 * span, { f: 1000, to: 2000, glide: 0.35, q: 1.2, points: [[0.1, 0.7 * gain], [0.3, 0.4 * gain], [0.45, 0]] });
        return Math.max(rush, wash, gasp);
    }

    // Each voice schedules its cue from time t and returns when its last sound ends.
    const voices = {
        // The plunge. A splash torn open and closing over as the diver goes under, a low push of water, then the air dragged down comes back
        // up behind: quick small bubbles first, then fewer and larger ones as the diver sinks away from them.
        dive(out, t) {
            tone(out, t, { f: 70, to: 40, glide: 0.25, points: strike(0.2, 0.3, 0.01) });
            const splash = hiss(out, t, { type: "lowpass", f: 3500, to: 250, glide: 0.45, q: -3, points: [[0.012, 0.45], [0.12, 0.25], [0.7, 0.00025, true], [0.705, 0]] });
            const trail = stream(out, t + 0.12, { count: 28, span: 1.3, small: 1.2, large: 3.5, grow: 1.6, when: (u) => u ** 1.7, gain: 0.07, fade: 0.7 });
            return Math.max(splash, trail);
        },

        // A wooden crate landing on the seabed: a dull thunk whose pitch drops at once, and a short knock of wood. A richer crate is heavier,
        // lower and a little longer. Every landing varies a little in pitch, filter and level.
        crate(out, t, tier) {
            const [f, length, weight, knock] = { low: [140, 0.07, 1, 1100], mid: [118, 0.1, 1.35, 850], high: [96, 0.13, 1.8, 650] }[tier];
            const pitch = f * out.vary(0.05);
            const gain = 0.16 * weight * out.vary(0.15);
            const end = tone(out, t, { f: pitch, to: 0.68 * pitch, glide: 0.035, points: strike(gain, length * out.vary(0.07)) });
            hiss(out, t, { f: knock * out.vary(0.15), q: 1.4, points: strike(1.6 * gain, 0.012 + 0.01 * weight, 0.001) });
            return end;
        },

        // A jackpot coin landing: the thud of its weight, then shackle and chain, a few short metal hits in a band from 1 to 2.5 kHz, each too
        // short and too broad to ring a note. The bigger the coin, the heavier the thud and the longer the chain.
        coin(out, t, tier) {
            const [hits, spread, weight] = { mini: [2, 0.03, 1], minor: [3, 0.07, 1.4], major: [5, 0.16, 2] }[tier];
            let end = tone(out, t, { f: 78 * out.vary(0.05), to: 52, glide: 0.06, points: strike(0.17 * weight ** 1.5, 0.1 + 0.05 * weight) });
            for (let i = 0; i < hits; i++) {
                const at = t + (i === 0 ? 0 : spread * (i / hits) * out.vary(0.4));
                const gain = 0.36 * weight * (i === 0 ? 1 : 0.4 + 0.5 * out.rnd());
                end = Math.max(end, hiss(out, at, { f: 1000 + 1500 * out.rnd(), q: 2.5, points: strike(gain, 0.02 + 0.015 * out.rnd(), 0.0008) }));
            }
            return end;
        },

        // A breath of air spent on a tick of the clock.
        breath(out, t) {
            return exhale(out, t, { length: 0.55 + 0.1 * out.rnd(), f: 520 * out.vary(0.1), rate: 18, gain: 0.09 });
        },

        // The clock is on its last breath. The world muffles as the air thins: the water closes over about a second and stays closed until the
        // round ends or air comes back, and the exhale is longer and slower.
        lastBreath(out, t) {
            glideWater(out.water, t, [[1.1, 550]]);
            return exhale(out, t, { length: 1.35, f: 420, rate: 10, gain: 0.1 });
        },

        // An air tank found: the steel cylinder lands, a low resonance damped at once under a short knock, the valve cracks with a hiss of
        // high air, and a short inhale as the breaths come back.
        tank(out, t) {
            tone(out, t, { f: 182 * out.vary(0.03), to: 176, glide: 0.2, points: strike(0.12, 0.22) });
            hiss(out, t, { f: 900, q: 1.5, points: strike(0.2, 0.018, 0.001) });
            hiss(out, t + 0.12, { type: "highpass", f: 2200, q: -3, points: [[0.02, 0.06], [0.3, 0.045], [0.4, 0]] });
            return hiss(out, t + 0.62, { f: 900, to: 1700, glide: 0.45, q: 1.2, points: [[0.25, 0.06], [0.42, 0.04], [0.5, 0]] });
        },

        // A crate let go on purpose: a dull push and a falling thunk as it drops away, then the air it held goes up past the diver. The
        // bubbles get smaller along the stream, so it climbs in pitch, which the ear takes for rising.
        jettison(out, t) {
            tone(out, t, { f: 125, to: 55, glide: 0.18, points: strike(0.16, 0.22, 0.004) });
            hiss(out, t, { type: "lowpass", f: 900, to: 200, glide: 0.25, q: -3, points: strike(0.15, 0.3, 0.01) });
            return stream(out, t + 0.1, { count: 16, span: 0.8, small: 1.5, large: 4.5, grow: 0.55, when: (u) => u ** 0.8, gain: 0.07, fade: 0.3 });
        },

        // The round ends. With nothing won the room tone sinks away in a short, low sigh. A win surfaces, further and for longer the more it
        // pays, and a big win starts with the hull groaning before the rush.
        surface(out, t, tier) {
            if (tier === "nothing") {
                glideWater(out.water, t, [[0.8, clear]]);
                return hiss(out, t, { type: "lowpass", f: 320, to: 180, glide: 0.9, q: -3, points: [[0.25, 0.05], [1, 0]] });
            }
            if (tier === "under") return surfacing(out, t, { top: 3200, hold: 0.4, count: 12, gain: 0.1 });
            if (tier === "over") return surfacing(out, t, { top: 6000, hold: 1.2, count: 40, gain: 0.17 });
            const hull = groan(out, t, { length: 2.4, gain: 0.13, points: [[0.25, 1], [0.7, 0.8], [1, 0]] });
            return Math.max(hull, surfacing(out, t + 1.8, { top: 10000, hold: 2, count: 70, gain: 0.12 }));
        },

        // The goal of the run: the big surface at full scale, the water opening all the way, and a long exhale of relief.
        goal(out, t) {
            const hull = groan(out, t, { length: 2.6, gain: 0.17, points: [[0.25, 1], [0.7, 0.8], [1, 0]] });
            const rush = surfacing(out, t + 2, { top: 16000, hold: 3, count: 110, gain: 0.14 });
            return Math.max(hull, rush, exhale(out, t + 3.3, { length: 1.8, f: 380, rate: 9, gain: 0.12 }));
        },

        // Out of credits: the hull groans and sinks lower and lower while the water closes over it into silence. Once it is quiet the water
        // opens again, unheard, for whatever comes next.
        bust(out, t) {
            glideWater(out.water, t, [[3.5, 180], [4.5, 180], [6.5, clear]]);
            return groan(out, t, { length: 3.8, from: 42, to: 26, gain: 0.11, points: [[0.15, 1], [1, 0]] });
        },

        // A new find in the log: a short hollow knock, two damped modes of an empty box, and a few small bubbles. It sits under everything.
        find(out, t) {
            const f = 200 * out.vary(0.04);
            tone(out, t, { f, to: 0.93 * f, glide: 0.05, points: strike(0.06, 0.07) });
            tone(out, t, { f: 2.3 * f, points: strike(0.024, 0.04) });
            hiss(out, t, { f: 600, q: 1, points: strike(0.06, 0.01, 0.001) });
            return stream(out, t + 0.07, { count: 4, span: 0.25, small: 1.5, large: 3, gain: 0.03 });
        },

        // A button press: a soft click, damped by the water. Barely there.
        tick(out, t) {
            return hiss(out, t, { f: 700 * out.vary(0.2), q: 0.8, points: strike(0.06, 0.012, 0.0005) });
        },
    };

    function schedule(target, name, options) {
        const voice = voices[name];
        if (!voice) return 0;
        const rnd = randomFrom(options.seed ?? Math.floor(Math.random() * 2 ** 32));
        const out = { ctx: target.ctx, input: target.water, water: target.water.frequency, rnd, vary: (spread) => 1 + spread * (2 * rnd() - 1) };
        let t = target.ctx.currentTime + 0.01;
        // Crates and coins that land in one spin come one after another, not as one stacked thump.
        if (name === "crate" || name === "coin") t = target.landed = Math.max(t, (target.landed ?? -1) + 0.05 + 0.05 * rnd());
        const choices = tiers[name];
        return voice(out, t, choices?.includes(options.tier) ? options.tier : choices?.[0]);
    }

    // A hidden page makes no sound, so the context sleeps until the page is seen again.
    const wake = () => {
        if (document.hidden) {
            waking = null;
            context.suspend().catch(() => { });
            return;
        }
        wokenAt = performance.now();
        waking = context.resume().catch(() => { });
    };

    // Makes or wakes the context. Call it from a user gesture; browsers keep a context made without one silent. It returns nothing, because
    // a blocked context may never finish resuming and a caller that awaited it would wait for ever.
    function unlock() {
        if (!context) {
            if (!window.AudioContext) return;
            try { context = new AudioContext({ latencyHint: "interactive" }); } catch { return; }
            live = bus(context, isMuted() ? 0 : level);
            document.addEventListener("visibilitychange", wake);
        }
        wake();
    }

    window.lastBreathSound = {
        cues: Object.fromEntries(Object.keys(voices).map((name) => [name, tiers[name] ?? []])),
        unlock,
        isMuted,

        // Plays nothing until a gesture has unlocked the context, while muted, or while the browser keeps the context from running.
        play(name, options = {}) {
            if (!context && navigator.userActivation?.isActive) unlock();
            if (!live || isMuted()) return;
            if (context.state === "running") schedule(live, name, options);
            // Firefox and Safari report a new context as suspended until resume() settles, so a cue from the gesture that woke it waits for
            // that. Only for a second: a context the browser holds back never plays a pile of old cues at once.
            else if (waking && performance.now() - wokenAt < 1000) {
                waking.then(() => {
                    if (context.state === "running" && !isMuted()) schedule(live, name, options);
                });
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

        // Opens the water again after the last breath, when air comes back or the round is left without a surface.
        releaseMuffle() {
            if (live) glideWater(live.water.frequency, context.currentTime, [[0.8, clear]]);
        },

        // Renders one cue offline at 44.1 kHz, for tests and files. Without `seconds` the samples stop just after the cue does. Below -3 dBFS
        // the limiter changes nothing, so a render that peaks under it is also what went into it.
        async render(name, options = {}, seconds) {
            if (!window.OfflineAudioContext) return new Float32Array(0);
            const ctx = new OfflineAudioContext(1, Math.ceil((seconds ?? 7) * rate), rate);
            const end = schedule(bus(ctx, level), name, options);
            const samples = (await ctx.startRendering()).getChannelData(0);
            return seconds ? samples : samples.slice(0, Math.ceil((end + 0.02) * rate));
        },
    };
})();
