import { expect, test, type Page } from "@playwright/test";
import { diveButton, open } from "./play";

type Cue = { finite: boolean; peak: number; rms: number; dc: number; end: number; seconds: number; energy: number };

// Playwright's WebKit build for Windows ships without Web Audio, so a test that renders or plays skips in a browser that has none. Safari on
// macOS and iOS has it. What the sound does without it is tested on its own, in every engine.
const needsWebAudio = async (page: Page) =>
  test.skip(!(await page.evaluate(() => typeof OfflineAudioContext === "function")), "this browser build has no Web Audio");

// Counts every voice the sound makes, where the browser has Web Audio.
const countVoices = () => {
  const counted = window as any;
  counted.voices = 0;
  for (const name of ["OscillatorNode", "AudioBufferSourceNode"]) {
    const Real = counted[name];
    if (!Real) continue;
    counted[name] = class extends Real {
      constructor(...args: any[]) {
        super(...args);
        counted.voices++;
      }
    };
  }
};

// Renders every cue and tier offline with one seed and works out its numbers in the page. A cue lasts from its first sample above -60 dB
// of its peak to its last, and its RMS and offset are taken over that span.
const renderAll = (page: Page, seed: number): Promise<Record<string, Cue>> =>
  page.evaluate(async (seed) => {
    const sound = (window as any).lastBreathSound;
    const cues: Record<string, Cue> = {};
    for (const [name, tiers] of Object.entries(sound.cues as Record<string, string[]>)) {
      for (const tier of tiers.length > 0 ? tiers : [undefined]) {
        const samples: Float32Array = await sound.render(name, { tier, seed });
        const peak = samples.reduce((most, value) => Math.max(most, Math.abs(value)), 0);
        const first = samples.findIndex((value) => Math.abs(value) > peak / 1000);
        const last = samples.findLastIndex((value) => Math.abs(value) > peak / 1000);
        let sum = 0;
        let squares = 0;
        for (let i = first; i <= last; i++) {
          sum += samples[i];
          squares += samples[i] ** 2;
        }
        const count = last - first + 1;
        cues[tier ? `${name}-${tier}` : name] = {
          finite: samples.every((value) => Number.isFinite(value)),
          peak: 20 * Math.log10(peak),
          rms: 10 * Math.log10(squares / count),
          dc: Math.abs(sum / count),
          end: samples[samples.length - 1],
          seconds: count / 44100,
          energy: squares,
        };
      }
    }
    return cues;
  }, seed);

test("every cue renders finite, under the limiter, without offset and within its length, and ends on silence", async ({ page }) => {
  await open(page);
  await needsWebAudio(page);
  const cues = await renderAll(page, 1);

  expect(Object.keys(cues)).toHaveLength(19);
  for (const [name, cue] of Object.entries(cues)) {
    expect(cue.finite, name).toBe(true);
    // The limiter starts at -3 dBFS and changes nothing below it, so a cue that peaks under it never reached it.
    expect(cue.peak, name).toBeLessThanOrEqual(-3);
    expect(cue.dc, name).toBeLessThan(0.01);
    expect(Math.round(cue.end * 32767), `${name} ends on a zero sample`).toBe(0);
    expect(cue.seconds, name).toBeLessThanOrEqual(name === "surface-big" || name === "goal" ? 6 : 4);
  }
  for (const crate of ["crate-low", "crate-mid", "crate-high"]) {
    expect(cues[crate].seconds, crate).toBeGreaterThanOrEqual(0.06);
    expect(cues[crate].seconds, crate).toBeLessThanOrEqual(0.14);
  }
  expect(cues.breath.seconds).toBeGreaterThanOrEqual(0.5);
  expect(cues.breath.seconds).toBeLessThanOrEqual(0.9);
  expect(cues.lastBreath.seconds).toBeGreaterThan(cues.breath.seconds);
});

test("the quiet cues sit at least 12 dB under a crate, and a richer crate is longer and heavier", async ({ page }) => {
  await open(page);
  await needsWebAudio(page);
  const cues = await renderAll(page, 1);

  for (const quiet of ["tick", "find", "surface-nothing"]) expect(cues[quiet].rms, quiet).toBeLessThanOrEqual(cues["crate-mid"].rms - 12);
  const [low, mid, high] = [cues["crate-low"], cues["crate-mid"], cues["crate-high"]];
  expect(low.seconds).toBeLessThan(mid.seconds);
  expect(mid.seconds).toBeLessThan(high.seconds);
  expect(low.energy).toBeLessThan(mid.energy);
  expect(mid.energy).toBeLessThan(high.energy);
  expect(cues["surface-big"].energy).toBeLessThan(cues.goal.energy);
});

// Chromium does not promise bit-identical offline renders: a cue with many voices differs by about 1e-7 from one render to the next,
// far under one step of a 16-bit file (3e-5). A cue without a seed varies by far more than that.
test("a fixed seed renders every cue the same way twice, and without one no two renders are alike", async ({ page }) => {
  await open(page);
  await needsWebAudio(page);
  const gaps = await page.evaluate(async () => {
    const sound = (window as any).lastBreathSound;
    const gap = (a: Float32Array, b: Float32Array) =>
      a.length !== b.length ? Infinity : a.reduce((most, value, i) => Math.max(most, Math.abs(value - b[i])), 0);
    const found: Record<string, { seeded: number; free: number }> = {};
    for (const [name, tiers] of Object.entries(sound.cues as Record<string, string[]>)) {
      for (const tier of tiers.length > 0 ? tiers : [undefined]) {
        found[tier ? `${name}-${tier}` : name] = {
          seeded: gap(await sound.render(name, { tier, seed: 5 }), await sound.render(name, { tier, seed: 5 })),
          free: gap(await sound.render(name, { tier }), await sound.render(name, { tier })),
        };
      }
    }
    return found;
  });

  for (const [name, { seeded, free }] of Object.entries(gaps)) {
    expect(seeded, name).toBeLessThan(1e-6);
    expect(free, name).toBeGreaterThan(1e-3);
  }
});

test("sound is on by default and the mute setting survives a reload", async ({ page }) => {
  const muted = () => page.evaluate(() => (window as any).lastBreathSound.isMuted() as boolean);
  const reload = async () => {
    await page.reload();
    await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
  };
  await open(page);
  expect(await muted()).toBe(false);

  await page.evaluate(() => (window as any).lastBreathSound.setMuted(true));
  expect(await page.evaluate(() => localStorage.getItem("lastbreath.sound"))).toBe("off");
  await reload();
  expect(await muted()).toBe(true);

  await page.evaluate(() => (window as any).lastBreathSound.setMuted(false));
  await reload();
  expect(await muted()).toBe(false);
});

// Playwright's evaluate counts as a user gesture in Chromium, and a cue played in a gesture unlocks the sound, so the early cues are played
// from the page's own load event, where there is no gesture.
test("nothing is made at load, and a cue played before unlock does nothing and does not throw", async ({ page }) => {
  const errors: Error[] = [];
  page.on("pageerror", (error) => errors.push(error));
  await page.addInitScript(() => {
    const counted = window as any;
    counted.contexts = 0;
    if (counted.AudioContext) {
      counted.AudioContext = class extends AudioContext {
        constructor(options?: AudioContextOptions) {
          super(options);
          counted.contexts++;
        }
      };
    }
    addEventListener("load", () => {
      const sound = counted.lastBreathSound;
      for (const name of Object.keys(sound.cues)) sound.play(name);
      sound.releaseMuffle();
      counted.playedEarly = true;
    });
  });
  await open(page);

  expect(await page.evaluate(() => [(window as any).playedEarly, (window as any).contexts])).toEqual([true, 0]);
  expect(errors).toEqual([]);
});

// Firefox, and Safari by its documentation, report a new context as suspended until resume() settles, so the cue of the gesture that makes
// the context has to wait for it. Chromium runs a new context at once.
test("a cue played in the gesture that unlocks the sound is heard", async ({ page }) => {
  await page.addInitScript(countVoices);
  await open(page);
  await needsWebAudio(page);
  await page.evaluate(() => {
    const sound = (window as any).lastBreathSound;
    document.addEventListener("click", () => {
      sound.unlock();
      sound.play("tick");
    }, { once: true });
  });
  await page.getByRole("heading", { name: "Salvage what you can before your air runs out." }).click();

  await expect.poll(() => page.evaluate(() => (window as any).voices)).toBeGreaterThan(0);
});

test("while the browser holds the context suspended, every call is a silent no-op", async ({ page }) => {
  const errors: Error[] = [];
  page.on("pageerror", (error) => errors.push(error));
  await page.addInitScript(countVoices);
  // Stands in for a context that the autoplay policy keeps suspended: resume() never settles.
  await page.addInitScript(() => {
    const counted = window as any;
    if (!counted.AudioContext) return;
    counted.AudioContext = class extends AudioContext {
      constructor(options?: AudioContextOptions) {
        super(options);
        counted.held = this;
        this.suspend();
      }
      resume() {
        return new Promise<void>(() => { });
      }
    };
  });
  await open(page);
  await needsWebAudio(page);
  expect(await page.evaluate(() => (window as any).lastBreathSound.unlock())).toBeUndefined();
  await expect.poll(() => page.evaluate(() => (window as any).held?.state)).toBe("suspended");

  const voices = await page.evaluate(() => {
    const sound = (window as any).lastBreathSound;
    for (const [name, tiers] of Object.entries(sound.cues as Record<string, string[]>)) sound.play(name, { tier: tiers[0] });
    sound.setLevel(0.5);
    sound.releaseMuffle();
    return (window as any).voices;
  });
  expect(voices).toBe(0);
  // The count itself works: a render makes voices.
  expect(await page.evaluate(async () => (await (window as any).lastBreathSound.render("tick", { seed: 1 }), (window as any).voices))).toBeGreaterThan(0);
  expect(errors).toEqual([]);
});

// The test takes Web Audio away where the browser has it. Playwright's WebKit for Windows has none to take.
test("with no Web Audio at all, every call is a silent no-op and a render is empty", async ({ page }) => {
  const errors: Error[] = [];
  page.on("pageerror", (error) => errors.push(error));
  await page.addInitScript(() => {
    (window as any).AudioContext = undefined;
    (window as any).OfflineAudioContext = undefined;
  });
  await open(page);
  const rendered = await page.evaluate(async () => {
    const sound = (window as any).lastBreathSound;
    sound.unlock();
    sound.play("dive");
    sound.setMuted(true);
    sound.setLevel(0.3);
    sound.releaseMuffle();
    return (await sound.render("dive")).length;
  });
  expect(rendered).toBe(0);
  expect(errors).toEqual([]);
});
