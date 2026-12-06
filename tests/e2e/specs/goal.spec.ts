import { expect, test, type Page } from "@playwright/test";
import { chooseBet, diveButton, open, playOut, summary } from "./play";

// Classic seed 1 pays 2.5 times a bet of 1.00, seed 2 pays nothing, and seed 154 pays 21.65 times the bet and lands a Minor, which is a Big win.
// A page opened with ?seed=N plays seed N first. A run is stored under lastbreath.run, and a test starts one near the goal by writing it before
// the page loads. The moment of surfacing has a good deal that moves, so geometry is read with reduced motion.

const run = (over: object = {}) => ({ balance: 1999, dives: 400, bet: 380, returned: 379, best: null, pending: 0, end: "None", newBest: false, ...over });

async function startWith(page: Page, value: object) {
  await page.addInitScript((entry) => {
    if (localStorage.getItem("lastbreath.run") === null) localStorage.setItem("lastbreath.run", JSON.stringify(entry));
  }, value);
}

async function playRound(page: Page) {
  await diveButton(page).click();
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();
}

const surfaced = (page: Page) => page.getByRole("region", { name: "Back at the surface." });
const seeRun = (page: Page) => page.getByRole("button", { name: "See your run" });
const bar = (page: Page) => page.getByRole("progressbar", { name: "Progress to the goal" });
const fill = (page: Page) => bar(page).evaluate((track) => track.firstElementChild!.getBoundingClientRect().width / track.clientWidth);

test("a round that reaches the goal ends in the moment of surfacing, and its button leads to the debrief", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await startWith(page, run());
  await open(page, "/?seed=1");
  await playRound(page);

  await expect(page.getByTestId("balance")).toHaveText("2,000.50");
  await expect(bar(page), "the bar waits at the share before the round while the result is shown").toHaveAttribute("aria-valuenow", "1998.00");
  await expect(surfaced(page)).toHaveCount(0);

  await page.getByRole("button", { name: "Continue" }).click();

  await expect(surfaced(page)).toBeVisible();
  await expect(surfaced(page).getByRole("heading", { name: "Back at the surface." })).toBeVisible();
  await expect(surfaced(page).getByTestId("surfaced-balance")).toHaveText("2,000.50");
  await expect(surfaced(page)).toContainText("Goal 2,000.00 reached.");
  await expect(seeRun(page)).toBeFocused();
  await expect(bar(page)).toHaveAttribute("aria-valuenow", "2000.00");
  expect(await fill(page)).toBeCloseTo(1, 2);
  await expect(page.getByRole("heading", { name: "You reached 2,000.00." })).toHaveCount(0);

  await seeRun(page).click();

  await expect(page.getByRole("heading", { name: "You reached 2,000.00." })).toBeVisible();
  await expect(page.getByRole("button", { name: "Start a new run" })).toBeFocused();
  await expect(surfaced(page)).toHaveCount(0);
});

test("it comes after a round that was played out and not skipped, and after a Big win", async ({ page }) => {
  test.setTimeout(90_000);
  await startWith(page, run());
  await open(page, "/?seed=154");
  await diveButton(page).click();
  await playOut(page, { skip: false });
  await expect(page.getByTestId("balance")).toHaveText("2,019.65", { timeout: 10_000 });

  await page.getByRole("button", { name: "Continue" }).click();

  await expect(surfaced(page).getByTestId("surfaced-balance")).toHaveText("2,019.65");
  await expect(seeRun(page)).toBeFocused();
});

test("it is announced, and the debrief that follows it still has its own heading", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await startWith(page, run());
  await open(page, "/?seed=1");
  await playRound(page);
  await expect(page.locator("[aria-live]")).toContainText("You reached 2,000.00.");

  await page.getByRole("button", { name: "Continue" }).click();

  await expect(page.locator("[aria-live]")).toHaveText("Back at the surface. Balance 2,000.50 credits.");
});

test("with motion the water clears and the light comes down once, and the bar of the header fills", async ({ page }) => {
  await startWith(page, run({ balance: 1800 }));
  await open(page, "/?seed=154");
  await chooseBet(page, "10.00");
  await playRound(page);
  await expect(page.getByTestId("balance")).toHaveText("2,006.50");
  expect(await fill(page), "the bar is short of the goal until the player surfaces").toBeLessThan(0.92);

  await page.getByRole("button", { name: "Continue" }).click();
  await expect(surfaced(page)).toBeVisible();

  // The bubbles behind the page loop for ever, so only what belongs to the moment and the bar is looked at.
  const played = await page.evaluate(() =>
    document
      .getAnimations()
      .filter((animation) => (animation.effect as KeyframeEffect).target!.closest(".surfaced, .goal-track"))
      .map((animation) => ({
        name: animation instanceof CSSAnimation ? animation.animationName : (animation as CSSTransition).transitionProperty,
        iterations: (animation.effect as KeyframeEffect).getTiming().iterations,
      })),
  );
  const names = played.map((animation) => animation.name);
  expect(names.filter((name) => name === "descend")).toHaveLength(4);
  expect(names).toEqual(expect.arrayContaining(["clear", "surface", "width", "shimmer"]));
  expect(played.every((animation) => animation.iterations === 1), "nothing repeats").toBe(true);

  await expect.poll(() => fill(page), { timeout: 5_000 }).toBeCloseTo(1, 2);
});

test("with reduced motion the moment is as it ends at once, with nothing moving", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await startWith(page, run({ balance: 1800 }));
  await open(page, "/?seed=154");
  await chooseBet(page, "10.00");
  await playRound(page);
  expect(await fill(page)).toBeLessThan(0.92);

  await page.getByRole("button", { name: "Continue" }).click();

  await expect(surfaced(page)).toBeVisible();
  const now = await page.evaluate(() => ({
    animations: document.getAnimations().length,
    moves: document.querySelector(".surfaced")!.classList.contains("moves"),
    title: Number(getComputedStyle(document.querySelector(".surfaced h2")!).opacity),
    button: Number(getComputedStyle(document.querySelector(".surfaced button")!).opacity),
  }));
  expect(now).toEqual({ animations: 0, moves: false, title: 1, button: 1 });
  expect(await fill(page)).toBeCloseTo(1, 2);
  await expect(seeRun(page)).toBeFocused();
});

test("a bust has no such moment and goes to the debrief as before", async ({ page }) => {
  await startWith(page, run({ balance: 0.39, dives: 120, bet: 150, returned: 149.2 }));
  await open(page, "/?seed=2");
  await chooseBet(page, "0.20");
  await playRound(page);

  await page.getByRole("button", { name: "Continue" }).click();

  await expect(page.getByRole("heading", { name: "You are out of credits." })).toBeVisible();
  await expect(surfaced(page)).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Start a new run" })).toBeFocused();
});

test("a reload after the moment shows the debrief and does not play it again", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await startWith(page, run());
  await open(page, "/?seed=1");
  await playRound(page);
  await page.getByRole("button", { name: "Continue" }).click();
  await expect(surfaced(page)).toBeVisible();

  await page.reload();

  await expect(page.getByRole("button", { name: "Start a new run" })).toBeVisible({ timeout: 60_000 });
  await expect(surfaced(page)).toHaveCount(0);
  await expect(bar(page)).toHaveAttribute("aria-valuenow", "2000.00");
});

for (const viewport of [
  { width: 1280, height: 800 },
  { width: 390, height: 844 },
  { width: 844, height: 390 },
]) {
  test(`at ${viewport.width} by ${viewport.height} the moment and its button are on screen and the page does not scroll`, async ({ page }) => {
    await page.setViewportSize(viewport);
    await page.emulateMedia({ reducedMotion: "reduce" });
    await startWith(page, run());
    await open(page, "/?seed=1");
    await playRound(page);
    await page.getByRole("button", { name: "Continue" }).click();
    await expect(surfaced(page)).toBeVisible();

    const fit = await page.evaluate(() => {
      const box = (selector: string) => document.querySelector(selector)!.getBoundingClientRect();
      const main = document.querySelector("main")!;
      return {
        panel: box(".surfaced"),
        title: box(".surfaced h2"),
        button: box(".surfaced button"),
        header: box("header").bottom,
        footer: box("footer").top,
        pageScroll: document.documentElement.scrollHeight - innerHeight,
        mainScroll: main.scrollHeight - main.clientHeight,
        sideways: document.documentElement.scrollWidth - innerWidth,
      };
    });
    expect(fit.panel.top, "below the header").toBeGreaterThanOrEqual(fit.header);
    expect(fit.panel.bottom, "above the footer").toBeLessThanOrEqual(fit.footer);
    expect(fit.panel.left).toBeGreaterThanOrEqual(0);
    expect(fit.panel.right).toBeLessThanOrEqual(viewport.width);
    expect(fit.title.left).toBeGreaterThanOrEqual(fit.panel.left);
    expect(fit.title.right).toBeLessThanOrEqual(fit.panel.right);
    expect(fit.button.top).toBeGreaterThanOrEqual(fit.panel.top);
    expect(fit.button.bottom).toBeLessThanOrEqual(fit.panel.bottom);
    expect(fit.pageScroll).toBeLessThanOrEqual(0);
    expect(fit.mainScroll).toBeLessThanOrEqual(0);
    expect(fit.sideways).toBeLessThanOrEqual(0);
  });
}
