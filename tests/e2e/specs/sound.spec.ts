import { expect, test, type Page } from "@playwright/test";
import { atRest, diveButton, offer, open, playOut, summary } from "./play";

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

// What the game asks of the sound. The calls of the page to lastBreathSound are written down, in order, and still go through, so that the voices
// they make can be counted as well.
type Call = [string, ...any[]];

const spy = () => {
  const watched = window as any;
  watched.calls = [];
  addEventListener("DOMContentLoaded", () => {
    const sound = watched.lastBreathSound;
    for (const method of ["play", "stop", "unlock", "releaseMuffle"]) {
      const real = sound[method];
      sound[method] = (...args: any[]) => {
        watched.calls.push([method, ...args]);
        return real.apply(sound, args);
      };
    }
  });
};

const calls = (page: Page) => page.evaluate(() => (window as any).calls as Call[]);
const plays = async (page: Page) =>
  (await calls(page)).filter(([method]) => method === "play").map(([, name, options]) => ({ name: name as string, tier: (options?.tier ?? null) as string | null, delay: (options?.delay ?? 0) as number }));
const heard = async (page: Page) => (await plays(page)).map(({ name, tier }) => (tier ? `${name} ${tier}` : name));

const soundSwitch = (page: Page) => page.getByRole("switch", { name: "Sound", exact: true });
const plate = (page: Page) => page.locator(".result-plate");

async function listen(page: Page) {
  await page.addInitScript(spy);
  await page.addInitScript(watchVoices);
}

// Crate and coin tiers as the board shows them at the end of a Classic round, which never loses a tile: the value of a crate in times the bet.
const onBoard = (page: Page) =>
  page.evaluate(() => {
    const tiles = [...document.querySelectorAll(".tile")];
    const crates = tiles.filter((tile) => tile.classList.contains("tile-crate")).map((tile) => parseFloat(tile.getAttribute("title")!));
    return {
      crates: crates.map((times) => (times <= 0.25 ? "crate low" : times <= 1 ? "crate mid" : "crate high")).sort(),
      coins: tiles.filter((tile) => /tile-(mini|minor|major)\b/.test(tile.className)).map((tile) => `coin ${/tile-(mini|minor|major)\b/.exec(tile.className)![1]}`).sort(),
    };
  });

test("pressing Dive unlocks the sound before anything else and then plays the dive, on a dive and on today's dive", async ({ page }) => {
  await listen(page);
  await open(page, "/?seed=2&day=2026-12-02");
  await diveButton(page).click();
  await expect.poll(async () => (await plays(page)).length).toBeGreaterThan(0);

  expect((await calls(page)).slice(0, 2).map(([method, name]) => [method, name])).toEqual([["unlock", undefined], ["play", "dive"]]);
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();
  await page.getByRole("button", { name: "Change dive" }).click();

  const before = (await calls(page)).length;
  await page.getByRole("button", { name: "Play today's dive" }).click();
  await expect.poll(async () => (await calls(page)).length).toBeGreaterThan(before + 1);
  expect((await calls(page)).slice(before, before + 2).map(([method, name]) => [method, name])).toEqual([["unlock", undefined], ["play", "dive"]]);
});

test("a round played at its own pace sounds what the board shows as it lands, then one surface, then the find", async ({ page }) => {
  test.setTimeout(90_000);
  await listen(page);
  await open(page, "/?seed=154");
  await needsWebAudio(page);
  await diveButton(page).click();
  await playOut(page, { skip: false });
  await atRest(page);
  await page.waitForTimeout(300);

  const names = await heard(page);
  const board = await onBoard(page);
  expect(board.coins, "seed 154 lands one Minor").toEqual(["coin minor"]);
  expect(names.filter((name) => name.startsWith("crate")).sort()).toEqual(board.crates);
  expect(names.filter((name) => name.startsWith("coin")).sort()).toEqual(board.coins);
  expect(names.filter((name) => name === "breath" || name === "lastBreath").length, "a breath for the spins that took air").toBeGreaterThan(1);
  expect(names[0]).toBe("dive");
  expect(names.slice(-2), "one end cue, then the find").toEqual(["surface big", "find"]);
  expect(names.filter((name) => name.startsWith("surface"))).toHaveLength(1);
  expect((await plays(page)).at(-1)!.delay, "the find follows the end cue by half a second").toBe(0.5);
  await expect.poll(() => voices(page)).toBeGreaterThan(names.length - 2);
});

for (const [seed, tier, kind] of [[2, "nothing", "zero"], [5, "under", "under"], [1, "over", "over"], [154, "big", "big"]] as const) {
  test(`a round that ends ${kind === "zero" ? "with nothing" : kind === "under" ? "under the bet" : kind === "over" ? "over the bet" : "in a big win"} plays one surface cue of the tier of its plate`, async ({ page }) => {
    await listen(page);
    await open(page, `/?seed=${seed}`);
    await diveButton(page).click();
    await page.keyboard.press("s");
    await expect(summary(page)).toBeVisible();

    await expect(plate(page)).toHaveClass(new RegExp(`\\b${kind}\\b`));
    const surfaces = (await plays(page)).filter(({ name }) => name === "surface");
    expect(surfaces.map(({ tier }) => tier)).toEqual([tier]);
  });
}

test("skipping a round plays no burst of queued cues, only the end of the round", async ({ page }) => {
  await listen(page);
  await open(page, "/?seed=154");
  await diveButton(page).click();
  await expect.poll(async () => (await heard(page)).some((name) => /^(crate|coin|breath)/.test(name)), { timeout: 20_000 }).toBe(true);
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();

  const all = await calls(page);
  const stopped = all.findLastIndex(([method]) => method === "stop");
  expect(stopped, "the pending cues were stopped").toBeGreaterThan(0);
  expect(all.slice(stopped + 1).filter(([method]) => method === "play").map(([, name]) => name), "and only the end of the round was played after").toEqual(["surface", "find"]);

  await page.keyboard.press("s");
  await page.waitForTimeout(500);
  expect((await calls(page)).length, "a press of S on the plate plays nothing").toBe(all.length);
});

test("a skip at once, before the first spin, plays the dive and the end of the round and nothing between", async ({ page }) => {
  await listen(page);
  await open(page, "/?seed=154");
  await diveButton(page).click();
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();

  expect(await heard(page)).toEqual(["dive", "surface big", "find"]);
});

test("a Tank round sounds its tanks, and the water opens before them", async ({ page }) => {
  await listen(page);
  await open(page, "/?seed=4");
  await page.keyboard.press("3");
  await diveButton(page).click();
  await expect(page.getByTestId("gain")).toBeVisible({ timeout: 30_000 });

  const all = await calls(page);
  const tank = all.findIndex(([method, name]) => method === "play" && name === "tank");
  expect(tank, "a tank landed and was heard").toBeGreaterThan(0);
  expect(all.slice(0, tank).some(([method]) => method === "releaseMuffle"), "air comes back before the tank is heard").toBe(true);
});

test("the goal is heard when the moment of surfacing opens, and the round that reached it plays no surface of its own", async ({ page }) => {
  await listen(page);
  await page.addInitScript(() => {
    if (localStorage.getItem("lastbreath.run") === null)
      localStorage.setItem("lastbreath.run", JSON.stringify({ balance: 1999, dives: 400, bet: 380, returned: 379, best: null, pending: 0, end: "None", newBest: false }));
  });
  await open(page, "/?seed=1");
  await diveButton(page).click();
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();
  await page.waitForTimeout(300);
  expect(await heard(page), "seed 1 pays 2.5 times the bet and reaches the goal").toEqual(["dive"]);

  await page.getByRole("button", { name: "Continue" }).click();
  await expect(page.getByRole("region", { name: "Back at the surface." })).toBeVisible();
  expect(await heard(page)).toEqual(["dive", "goal"]);
});

test("jettisoning a crate in Free Dive plays the jettison and opens the water, and keeping it does not", async ({ page }) => {
  await listen(page);
  await open(page, "/?seed=9");
  await page.keyboard.press("4");
  await diveButton(page).click();
  await expect(offer(page)).toBeVisible({ timeout: 20_000 });
  expect(await heard(page)).not.toContain("jettison");

  const before = (await calls(page)).length;
  await page.keyboard.press("j");
  await expect.poll(async () => (await heard(page)).includes("jettison")).toBe(true);
  expect((await calls(page)).slice(before).map(([method, name]) => (method === "play" ? name : method)).slice(0, 2)).toEqual(["jettison", "releaseMuffle"]);
  expect((await heard(page)).filter((name) => name === "jettison")).toHaveLength(1);
});

test("today's dive sounds like any other round, with no find", async ({ page }) => {
  await listen(page);
  await open(page, "/?day=2026-12-02");
  await page.getByRole("button", { name: "Play today's dive" }).click();
  await playOut(page);

  const names = await heard(page);
  expect(names[0]).toBe("dive");
  expect(names.filter((name) => name.startsWith("surface"))).toHaveLength(1);
  expect(names).not.toContain("find");
});

test("reduced motion does not mute: the round still makes sound", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await listen(page);
  await open(page, "/?seed=154");
  await needsWebAudio(page);
  await diveButton(page).click();
  await expect.poll(() => voices(page)).toBe(1);
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();

  expect(await heard(page)).toEqual(["dive", "surface big", "find"]);
  await expect.poll(() => voices(page)).toBe(3);
});

test("the sound switch is on at first, is remembered, and when it is off the round makes no sound and fetches nothing", async ({ page }) => {
  const seen = watchClips(page);
  await listen(page);
  await open(page, "/?seed=154");
  await needsWebAudio(page);
  const sound = soundSwitch(page);
  await expect(sound).toHaveAttribute("aria-checked", "true");

  await sound.click();
  await expect(sound).toHaveAttribute("aria-checked", "false");
  expect(await page.evaluate(() => localStorage.getItem("lastbreath.sound"))).toBe("off");
  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
  await expect(sound).toHaveAttribute("aria-checked", "false");

  await diveButton(page).click();
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();
  await page.waitForTimeout(1500);
  expect(await voices(page)).toBe(0);
  expect(seen.loaded).toEqual([]);

  await page.getByRole("button", { name: "Change dive" }).click();
  await sound.click();
  await expect(sound).toHaveAttribute("aria-checked", "true");
  expect(await page.evaluate(() => localStorage.getItem("lastbreath.sound"))).toBe("on");
  expect((await calls(page)).filter(([method]) => method === "unlock").length, "turning it on unlocks the sound").toBeGreaterThanOrEqual(2);
  await expect.poll(() => [...seen.loaded].sort()).toEqual(clips);
});

// The header is one row with the balance, the two switches and, in the maths view, the Math button.
for (const [width, height] of [[390, 844], [800, 1000], [667, 375], [844, 390], [1280, 800]]) {
  for (const maths of [false, true]) {
    test(`the sound switch fits the header at ${width} by ${height} in the ${maths ? "maths" : "player"} view, on and off, before a round and in one`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await open(page, "/?seed=4", { maths });
      const fit = async (label: string) => {
        const found = await page.evaluate(() => {
          const header = document.querySelector("header")!;
          const boxes = [...header.querySelectorAll("button")].filter((button) => button.offsetParent !== null).map((button) => button.getBoundingClientRect());
          return { wide: header.scrollWidth - header.clientWidth, page: document.documentElement.scrollWidth - innerWidth, height: header.getBoundingClientRect().height, boxes: boxes.map((box) => [box.left, box.top, box.right, box.bottom]) };
        });
        expect(found.wide, `${label}: the header does not overflow`).toBeLessThanOrEqual(0);
        expect(found.page, `${label}: the page does not scroll sideways`).toBeLessThanOrEqual(0);
        expect(found.height, `${label}: the header keeps its height`).toBeLessThan(height <= 512 ? 40 : width < 640 ? 72 : width < 896 ? 80 : 75);
        expect(found.boxes.length, `${label}: the two switches${maths ? " and Math" : ""} are there`).toBe(maths ? 3 : 2);
        for (const [i, [left, top, right, bottom]] of found.boxes.entries()) {
          expect(left, label).toBeGreaterThanOrEqual(0);
          expect(right, label).toBeLessThanOrEqual(width);
          expect(bottom, label).toBeLessThanOrEqual(height);
          for (const [otherLeft, otherTop, otherRight, otherBottom] of found.boxes.slice(i + 1)) {
            const apart = right <= otherLeft + 0.5 || otherRight <= left + 0.5 || bottom <= otherTop + 0.5 || otherBottom <= top + 0.5;
            expect(apart, `${label}: controls ${i} and the next one do not overlap`).toBe(true);
          }
        }
        expect(await soundSwitch(page).isVisible()).toBe(true);
      };

      for (const state of ["true", "false"]) {
        if ((await soundSwitch(page).getAttribute("aria-checked")) !== state) await soundSwitch(page).click();
        await fit(`selection, sound ${state}`);
        await page.keyboard.press("3");
        await diveButton(page).click();
        await expect(page.getByRole("button", { name: "Skip" })).toBeVisible();
        await fit(`in a round, sound ${state}`);
        await page.keyboard.press("s");
        await expect(summary(page)).toBeVisible();
        await atRest(page);
        await page.getByRole("button", { name: "Change dive" }).click();
        await expect(diveButton(page)).toBeVisible();
      }
    });
  }
}
