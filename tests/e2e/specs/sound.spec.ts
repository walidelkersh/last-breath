import { expect, test, type Page } from "@playwright/test";
import { diveButton, open } from "./play";

type Heard = { finite: boolean; peak: number; seconds: number; energy: number };

const clips = ["breath", "coin", "crate", "dive", "find", "surface", "tank"];

// Playwright's WebKit build for Windows ships without Web Audio, so a test that renders or plays skips in a browser that has none. Safari on
// macOS and iOS has it. What the sound does without it is tested on its own, in every engine.
const needsWebAudio = async (page: Page) =>
  test.skip(!(await page.evaluate(() => typeof OfflineAudioContext === "function")), "this browser build has no Web Audio");

// Writes down every voice the sound makes, where the browser has Web Audio: the rate and gain it was made with, when it was told to start and
// stop, and the context that holds it.
const watchVoices = () => {
  const watched = window as any;
  watched.voices = [];
  watched.starts = [];
  watched.stops = [];
  const { AudioBufferSourceNode, GainNode, AudioContext } = watched;
  if (!AudioBufferSourceNode) return;
  watched.AudioBufferSourceNode = class extends AudioBufferSourceNode {
    constructor(context: BaseAudioContext, options?: AudioBufferSourceOptions) {
      super(context, options);
      if (context instanceof AudioContext) watched.voices.push(options?.playbackRate);
    }
    start(when?: number) {
      if (this.context === watched.live) watched.starts.push(when);
      super.start(when);
    }
    stop(when?: number) {
      if (this.context === watched.live) watched.stops.push(when);
      super.stop(when);
    }
  };
  watched.gains = [];
  watched.GainNode = class extends GainNode {
    constructor(context: BaseAudioContext, options?: GainOptions) {
      super(context, options);
      if (context instanceof AudioContext && options?.gain !== undefined) watched.gains.push(options.gain);
    }
  };
  watched.AudioContext = class extends AudioContext {
    constructor(options?: AudioContextOptions) {
      super(options);
      watched.live = this;
    }
  };
};

const voices = (page: Page) => page.evaluate(() => (window as any).voices.length as number);

// Which of the clips the page asks for, and which of those requests fail.
function watchClips(page: Page) {
  const seen = { loaded: [] as string[], failed: [] as string[] };
  page.on("response", (response) => {
    const name = /\/sound\/([a-z]+)\.mp3$/.exec(response.url())?.[1];
    if (name) (response.ok() ? seen.loaded : seen.failed).push(name);
  });
  page.on("requestfailed", (request) => {
    if (/\/sound\/[a-z]+\.mp3$/.test(request.url())) seen.failed.push(request.url());
  });
  return seen;
}

// Renders cues offline, without variation, and works out what was heard: the peak, the time between the first and the last sample above
// -50 dBFS, and the energy.
const render = (page: Page, list: { name: string; tier?: string; at?: number }[]): Promise<Heard> =>
  page.evaluate(async (list) => {
    const samples: Float32Array = await (window as any).lastBreathSound.render(list, 6);
    const peak = samples.reduce((most, value) => Math.max(most, Math.abs(value)), 0);
    const first = samples.findIndex((value) => Math.abs(value) > 0.00316);
    const last = samples.findLastIndex((value) => Math.abs(value) > 0.00316);
    return {
      finite: samples.every((value) => Number.isFinite(value)),
      peak,
      seconds: first < 0 ? 0 : (last - first) / 44100,
      energy: samples.reduce((sum, value) => sum + value * value, 0),
    };
  }, list);

const once = (page: Page, name: string, tier?: string) => render(page, [{ name, tier }]);

test("nothing is fetched before the first unlock, and the seven clips load with no failed request after it", async ({ page }) => {
  const seen = watchClips(page);
  await open(page);
  await needsWebAudio(page);
  await page.waitForTimeout(1500);
  expect(seen.loaded, "no clip is asked for at load").toEqual([]);

  await page.evaluate(() => (window as any).lastBreathSound.unlock());
  await expect.poll(() => [...seen.loaded].sort()).toEqual(clips);
  expect(seen.failed).toEqual([]);
});

test("a player who has turned the sound off downloads nothing and makes no sound, and the setting survives a reload", async ({ page }) => {
  const seen = watchClips(page);
  await page.addInitScript(watchVoices);
  await open(page);
  await needsWebAudio(page);
  const muted = () => page.evaluate(() => (window as any).lastBreathSound.isMuted() as boolean);
  expect(await muted(), "sound is on by default").toBe(false);

  await page.evaluate(() => (window as any).lastBreathSound.setMuted(true));
  expect(await page.evaluate(() => localStorage.getItem("lastbreath.sound"))).toBe("off");
  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
  expect(await muted()).toBe(true);

  await page.evaluate(() => {
    const sound = (window as any).lastBreathSound;
    sound.unlock();
    for (const name of Object.keys(sound.cues)) sound.play(name);
  });
  await page.waitForTimeout(1500);
  expect(await voices(page)).toBe(0);
  expect(seen.loaded).toEqual([]);

  await page.evaluate(() => (window as any).lastBreathSound.setMuted(false));
  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
  expect(await muted()).toBe(false);
});

test("every cue maps to a clip that has sound in it, and the cues that are silent on purpose do not", async ({ page }) => {
  await open(page);
  await needsWebAudio(page);
  const cues = await page.evaluate(() => (window as any).lastBreathSound.cues as Record<string, string[]>);
  expect(cues).toEqual({
    dive: [],
    crate: ["low", "mid", "high"],
    coin: ["mini", "minor", "major"],
    breath: [],
    lastBreath: [],
    tank: [],
    jettison: [],
    find: [],
    surface: ["nothing", "under", "over", "big"],
    goal: [],
  });

  for (const [name, tiers] of Object.entries(cues)) {
    for (const tier of tiers.length > 0 ? tiers : [undefined]) {
      const label = tier ? `${name} ${tier}` : name;
      const heard = await once(page, name, tier);
      expect(heard.finite, label).toBe(true);
      if (name === "surface" && (tier === "nothing" || tier === "under")) expect(heard.peak, label).toBe(0);
      else expect(heard.peak, label).toBeGreaterThan(0.05);
    }
  }
  expect((await once(page, "bust")).peak, "a bust is silent").toBe(0);
  expect((await once(page, "tick")).peak, "the tick is gone").toBe(0);
  expect((await once(page, "crate", "no such tier")).energy, "an unknown tier takes the first").toBeCloseTo((await once(page, "crate", "low")).energy, 6);
});

test("a richer crate or coin is lower and louder, never higher, and the surface runs from over the bet to the goal in steps", async ({ page }) => {
  await open(page);
  await needsWebAudio(page);

  for (const [name, tiers] of [["crate", ["low", "mid", "high"]], ["coin", ["mini", "minor", "major"]]] as const) {
    const [low, mid, high] = await Promise.all(tiers.map((tier) => once(page, name, tier)));
    expect(low.seconds, name).toBeLessThan(mid.seconds);
    expect(mid.seconds, name).toBeLessThan(high.seconds);
    expect(high.seconds / low.seconds, `${name}: a rate of 0.84 is about a fifth longer`).toBeGreaterThan(1.1);
    expect(low.energy, name).toBeLessThan(mid.energy);
    expect(mid.energy, name).toBeLessThan(high.energy);
  }

  const [over, big, goal] = [await once(page, "surface", "over"), await once(page, "surface", "big"), await once(page, "goal")];
  expect(over.seconds, "over the bet is cut short").toBeLessThanOrEqual(1.5);
  expect(big.seconds).toBeGreaterThan(1.8);
  expect(over.energy).toBeLessThan(big.energy);
  expect(big.energy).toBeLessThan(goal.energy);
  expect((await once(page, "jettison")).energy, "a crate let go is quieter than a crate landing").toBeLessThan((await once(page, "crate", "low")).energy);
});

// The limiter is a fixed curve that bends the signal towards 0 dBFS above -3 dBFS. A cue on its own stays under it, so the same cues rendered one at
// a time and added up show what the pile would have been without it.
test("the limiter keeps a pile of cues under 0 dBFS", async ({ page }) => {
  await open(page);
  await needsWebAudio(page);

  const spec = await render(page, [{ name: "crate", tier: "high" }, { name: "coin", tier: "major", at: 0.01 }, { name: "surface", tier: "big" }]);
  expect(spec.finite).toBe(true);
  expect(spec.peak, "a high crate, a major coin and the surface").toBeLessThanOrEqual(1);

  const pile = [{ name: "goal" }, { name: "goal" }, { name: "surface", tier: "big" }, { name: "dive" }, { name: "tank" }, { name: "crate", tier: "high" }];
  const raw = await page.evaluate(async (pile) => {
    const sound = (window as any).lastBreathSound;
    const sum = new Float32Array(6 * 44100);
    for (const cue of pile) (await sound.render([cue], 6) as Float32Array).forEach((value, i) => (sum[i] += value));
    return sum.reduce((most, value) => Math.max(most, Math.abs(value)), 0);
  }, pile);
  const piled = await render(page, pile);
  expect(raw, "without a limiter this pile clips").toBeGreaterThan(1.2);
  expect(piled.peak, "with it the pile is bent and not cut").toBeGreaterThan(0.9);
  expect(piled.peak).toBeLessThanOrEqual(1);
});

// Playwright's evaluate counts as a user gesture in Chromium, and a cue played in a gesture unlocks the sound, so the early cues are played
// from the page's own load event, where there is no gesture.
test("nothing is made at load, and a cue played before unlock does nothing and does not throw", async ({ page }) => {
  const errors: Error[] = [];
  const seen = watchClips(page);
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
      sound.stop();
      sound.releaseMuffle();
      counted.playedEarly = true;
    });
  });
  await open(page);
  await page.waitForTimeout(500);

  expect(await page.evaluate(() => [(window as any).playedEarly, (window as any).contexts])).toEqual([true, 0]);
  expect(seen.loaded).toEqual([]);
  expect(errors).toEqual([]);
});

// Firefox, and Safari by its documentation, report a new context as suspended until resume() settles, so the cue of the gesture that makes
// the context has to wait for it, and for its clip. Chromium runs a new context at once.
test("a cue played in the gesture that unlocks the sound is heard", async ({ page }) => {
  await page.addInitScript(watchVoices);
  await open(page);
  await needsWebAudio(page);
  await page.evaluate(() => {
    const sound = (window as any).lastBreathSound;
    document.addEventListener("click", () => {
      sound.unlock();
      sound.play("find");
    }, { once: true });
  });
  await page.getByRole("heading", { name: "Salvage what you can before your air runs out." }).click();

  await expect.poll(() => voices(page)).toBeGreaterThan(0);
});

test("every play varies a little, crates in one spin land 50 to 100 ms apart, and stop drops what is waiting", async ({ page }) => {
  await page.addInitScript(watchVoices);
  await open(page);
  await needsWebAudio(page);
  await page.evaluate(() => (window as any).lastBreathSound.unlock());
  await expect.poll(() => page.evaluate(() => (window as any).live?.state)).toBe("running");
  await page.waitForTimeout(500);

  await page.evaluate(() => {
    const sound = (window as any).lastBreathSound;
    (window as any).gains.length = 0;
    for (let i = 0; i < 24; i++) sound.play("crate", { tier: "low" });
  });
  await expect.poll(() => voices(page)).toBe(24);
  const found = await page.evaluate(() => {
    const watched = window as any;
    return { rates: watched.voices as number[], gains: watched.gains as number[], starts: watched.starts as number[] };
  });
  for (const rate of found.rates) {
    expect(rate).toBeGreaterThanOrEqual(0.96);
    expect(rate).toBeLessThanOrEqual(1.04);
  }
  expect(Math.max(...found.rates) - Math.min(...found.rates), "the rate is not the same twice").toBeGreaterThan(0.02);
  expect(found.gains).toHaveLength(24);
  expect(Math.max(...found.gains) - Math.min(...found.gains), "nor the gain").toBeGreaterThan(0.05);
  expect(Math.min(...found.gains)).toBeGreaterThanOrEqual(10 ** (-1.5 / 20) - 1e-6);
  expect(Math.max(...found.gains)).toBeLessThanOrEqual(10 ** (1.5 / 20) + 1e-6);
  const gaps = found.starts.slice(1).map((time, i) => time - found.starts[i]);
  for (const gap of gaps) {
    expect(gap).toBeGreaterThanOrEqual(0.05 - 1e-6);
    expect(gap).toBeLessThanOrEqual(0.1 + 1e-6);
  }

  // Twenty-four crates are scheduled up to two seconds ahead. Stop takes every one of them, started or not, and the next cue is heard.
  const stopped = await page.evaluate(() => {
    const watched = window as any;
    watched.stops.length = 0;
    watched.lastBreathSound.stop();
    return { stops: watched.stops.length as number, now: watched.live.currentTime as number, latest: Math.max(...(watched.stops as number[])) };
  });
  expect(stopped.stops).toBeGreaterThanOrEqual(15);
  expect(stopped.latest - stopped.now, "fades out within a tenth of a second").toBeLessThan(0.1);
  await page.evaluate(() => (window as any).lastBreathSound.play("find"));
  await expect.poll(() => voices(page)).toBe(25);
});

test("stop drops a cue still waiting for its clip, and a clip that fails drops its cue, throws nothing and is fetched again at the next unlock", async ({ page }) => {
  const errors: Error[] = [];
  page.on("pageerror", (error) => errors.push(error));
  let block = true;
  await page.route("**/sound/dive.mp3", (route) => (block ? route.abort() : route.continue()));
  await page.addInitScript(watchVoices);
  await open(page);
  await needsWebAudio(page);
  await page.evaluate(() => {
    const sound = (window as any).lastBreathSound;
    sound.unlock();
    sound.play("dive");
    sound.play("find");
    sound.stop();
  });
  await page.waitForTimeout(1500);
  expect(await voices(page), "stop dropped the find that was waiting for its clip, and the dive had no clip").toBe(0);

  block = false;
  await page.evaluate(() => (window as any).lastBreathSound.unlock());
  await page.waitForTimeout(500);
  await page.evaluate(() => (window as any).lastBreathSound.play("dive"));
  await expect.poll(() => voices(page)).toBe(1);
  expect(errors).toEqual([]);
});

test("while the browser holds the context suspended, every call is a silent no-op", async ({ page }) => {
  const errors: Error[] = [];
  page.on("pageerror", (error) => errors.push(error));
  await page.addInitScript(watchVoices);
  // Stands in for a context that the autoplay policy keeps suspended: resume() never settles.
  await page.addInitScript(() => {
    const counted = window as any;
    if (!counted.AudioContext) return;
    const Watched = counted.AudioContext;
    counted.AudioContext = class extends Watched {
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
  await page.waitForTimeout(500);

  await page.evaluate(() => {
    const sound = (window as any).lastBreathSound;
    for (const [name, tiers] of Object.entries(sound.cues as Record<string, string[]>)) sound.play(name, { tier: tiers[0] });
    sound.setLevel(0.5);
    sound.releaseMuffle();
    sound.stop();
  });
  await page.waitForTimeout(1300);
  expect(await voices(page)).toBe(0);
  // The count itself works: a render makes voices, and the hold of the page does not stop a render.
  expect((await render(page, [{ name: "find" }])).peak).toBeGreaterThan(0);
  expect(errors).toEqual([]);
});

// The test takes Web Audio away where the browser has it. Playwright's WebKit for Windows has none to take.
test("with no Web Audio at all, every call is a silent no-op and a render is empty", async ({ page }) => {
  const errors: Error[] = [];
  const seen = watchClips(page);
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
    sound.stop();
    sound.setMuted(true);
    sound.setLevel(0.3);
    sound.releaseMuffle();
    return (await sound.render([{ name: "dive" }])).length;
  });
  expect(rendered).toBe(0);
  expect(seen.loaded).toEqual([]);
  expect(errors).toEqual([]);
});
