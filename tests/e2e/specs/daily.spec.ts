import { expect, test, type Page } from "@playwright/test";
import { diveButton, offer, open, sawAnimation, summary, tabTo, watchAnimations } from "./play";

// Today's dive is one sea of Free Dive for each date, so a page opened with ?day=yyyy-MM-dd always meets the same one. Each day below was played through
// the engine with the solver's table, answering the offers as noted. K keeps the cheapest crate and J jettisons it.
//  2026-12-02  a 1.00 crate (column 5, row 1) with two jettisons left, best to keep, then 0.50 crates, best to keep. K, K pays 9.00x with 2 of 2 best.
//              J, J pays 7.50x with none best.
//  2026-12-03  a 0.25 crate, best to jettison, then two 0.25 crates, best to jettison. K, K pays 1.50x with 1 of 2 best: the first keep gives up 0.094.
//  2026-12-04  two 0.25 crates, best to jettison, and again for the last one. J, J pays nothing with 2 of 2 best.
//  2026-12-05  a 0.50 and a 1.00 crate, best to keep. K pays 1.50x with 1 of 1 best. The dive of this day needed a second seed to reach an offer.
//  2026-12-06  0.25 and 0.50 crates, best to jettison, then to keep. J, K pays 1.50x with 2 of 2 best.
// The values come from the report of the solver, reports/solve-free.json: one 0.25 crate with two jettisons left is worth 0.384 kept and 0.479 jettisoned.

const play = (page: Page) => page.getByRole("button", { name: "Play today's dive" });
const entry = (page: Page) => page.locator(".daily");
const copy = (page: Page) => page.getByRole("button", { name: /^Cop(y result|ied)$/ });
const announcement = (page: Page) => page.locator("[aria-live]");
const stored = (page: Page, key: string) => page.evaluate((name) => JSON.parse(localStorage.getItem(name) ?? "null"), key);
const logButton = (page: Page) => page.locator("footer").getByRole("button", { name: "Log", exact: true });
const logDialog = (page: Page) => page.getByRole("dialog", { name: "Log" });
const back = (page: Page) => page.getByRole("button", { name: "Back to the dives" });

const run = (over: object = {}) => ({ balance: 1000, dives: 0, bet: 0, returned: 0, best: null, pending: 0, end: "None", newBest: false, ...over });

async function startWith(page: Page, items: Record<string, object>, maths = false) {
  await page.addInitScript(([entries, withMaths]) => {
    for (const [key, value] of Object.entries(entries as Record<string, object>)) if (localStorage.getItem(key) === null) localStorage.setItem(key, JSON.stringify(value));
    if (withMaths) localStorage.setItem("lastbreath.maths", "1");
  }, [items, maths] as const);
}

const played = (day: string, streak: number, over: object = {}) => ({ day, multiple: 0.5, offers: 2, right: 2, given: 0, left: false, streak, ...over });
const logWith = (...dailies: ReturnType<typeof played>[]) => ({ runs: 0, goals: 0, dives: 0, best: null, last: [], dailies, bestDaily: null });

// Answers the offers in order, with S to pass the pauses between them (S stops at an offer and never answers it), and waits for the result.
async function until(page: Page, ready: () => Promise<boolean>) {
  await expect
    .poll(
      async () => {
        if (await ready()) return true;
        await page.keyboard.press("s");
        return false;
      },
      { timeout: 30_000, intervals: [150] },
    )
    .toBe(true);
}

async function answer(page: Page, ...keys: ("k" | "j")[]) {
  for (const key of keys) {
    await until(page, () => offer(page).isVisible());
    await page.keyboard.press(key);
    await expect(offer(page)).toHaveCount(0);
  }
  await until(page, () => summary(page).isVisible());
}

async function playDay(page: Page, day: string, ...keys: ("k" | "j")[]) {
  await open(page, `/?day=${day}`);
  await play(page).click();
  await answer(page, ...keys);
}

test.describe("the entry", () => {
  test("is on the dive selection, with the date, one try and nothing staked, and Play is a button reached by Tab", async ({ page }) => {
    await open(page, "/?day=2026-12-02");

    await expect(entry(page)).toBeVisible();
    await expect(entry(page).getByRole("heading", { name: "Today's dive, 2 Dec 2026" })).toBeVisible();
    await expect(entry(page)).toContainText("The same sea for everyone. One try, nothing staked.");
    await expect(entry(page).getByTestId("daily-streak")).toHaveCount(0);
    await expect(copy(page)).toHaveCount(0);
    await tabTo(page, play(page));
    await expect(play(page)).toBeFocused();
    await expect(page.locator(".card")).toHaveCount(4);
  });

  test("takes the date of the player when no day is asked for, and when the day asked for is not a date", async ({ page }) => {
    const months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    const now = new Date();
    const today = `${now.getDate()} ${months[now.getMonth()]} ${now.getFullYear()}`;
    await open(page);
    await expect(entry(page).getByRole("heading")).toHaveText(`Today's dive, ${today}`);

    await open(page, "/?day=2026-13-45");
    await expect(entry(page).getByRole("heading")).toHaveText(`Today's dive, ${today}`);

    await open(page, "/?day=2026-2-3");
    await expect(entry(page).getByRole("heading")).toHaveText(`Today's dive, ${today}`);
  });
});

test.describe("the dive", () => {
  test("asks about the cheapest crate of the sea of the day, and shows no advice even with the advice on", async ({ page }) => {
    await startWith(page, {}, true);
    await page.addInitScript(() => localStorage.setItem("lastbreath.advice", "1"));
    await open(page, "/?day=2026-12-02");
    await play(page).click();

    await expect(offer(page)).toBeVisible({ timeout: 30_000 });
    await expect(page.locator(".offer-text")).toHaveText("Last breath. Drop your 1.00 crate (column 5, row 1) for one more breath?");
    await expect(page.getByTestId("advice")).toHaveCount(0);
    await expect(page.getByTestId("recommended")).toHaveCount(0);
    await expect(announcement(page)).not.toContainText("Recommended");
    await expect(page.locator(".tile.offered")).toHaveCount(1);
    await expect(page.getByRole("button", { name: "Keep", exact: true })).toBeFocused();
    await expect(page.getByText("Daily bet")).toBeVisible();
  });

  test("scores the calls: keeping both is 2 of 2 best on the day, and the award is shown as a multiple of the bet", async ({ page }) => {
    await playDay(page, "2026-12-02", "k", "k");

    await expect(page.getByTestId("win")).toHaveText("9.00");
    await expect(page.locator(".plate-win")).toContainText("× bet");
    await expect(page.getByTestId("calls")).toHaveText("Best call 2 of 2");
    await expect(page.locator(".plate-win")).not.toContainText("credits");
    await expect(announcement(page)).toContainText("Today's dive is over after 12 spins. Award 9.00 times the bet. Best call 2 of 2.");
    await expect(back(page)).toBeVisible();
    await expect(page.getByRole("button", { name: "Dive again" })).toHaveCount(0);
  });

  test("scores the calls of a day by what each was worth: a keep that best play would have jettisoned is wrong, whatever the award", async ({ page }) => {
    await playDay(page, "2026-12-03", "k", "k");

    // The award is 1.50, more than jettisoning twice pays on this day, and the calls still count 1 of 2.
    await expect(page.getByTestId("win")).toHaveText("1.50");
    await expect(page.getByTestId("calls")).toHaveText("Best call 1 of 2");
  });

  test("scores a jettison and then a keep, and a dive that pays nothing is still scored", async ({ page }) => {
    await playDay(page, "2026-12-06", "j", "k");
    await expect(page.getByTestId("win")).toHaveText("1.50");
    await expect(page.getByTestId("calls")).toHaveText("Best call 2 of 2");

    await playDay(page, "2026-12-04", "j", "j");
    await expect(summary(page)).toContainText("Surfaced with nothing");
    await expect(page.getByTestId("win")).toHaveText("0.00");
    await expect(page.getByTestId("calls")).toHaveText("Best call 2 of 2");
  });

  test("shows in the maths view what each call was worth in bets, and the expected value given up", async ({ page }) => {
    await startWith(page, {}, true);
    await playDay(page, "2026-12-03", "k", "k");

    const calls = page.getByTestId("call");
    await expect(calls).toHaveCount(2);
    await expect(calls.nth(0)).toHaveText("Kept. Keep: +0.384 · Jettison: +0.479 in bets. Gave up 0.094.");
    await expect(calls.nth(1)).toContainText("Best call.");
    await expect(page.getByTestId("given")).toHaveText("0.094");
    await expect(page.locator(".side")).toContainText("the luck of the sea is not in them");

    await back(page).click();
    await expect(page.getByTestId("daily-given")).toHaveText("Expected value given up: 0.094 bets.");
  });

  test("leaves the run exactly as it was, and the runs and the best round of the log", async ({ page }) => {
    const mid = run({ balance: 840, dives: 20, bet: 25, returned: 20, best: { multiple: 2.5, dive: "Classic Dive", bet: 1 } });
    await startWith(page, { "lastbreath.run": mid, "lastbreath.log": { runs: 2, goals: 1, dives: 60, best: { multiple: 21.65, dive: "Classic Dive", bet: 1 }, last: [] } });
    await open(page, "/?day=2026-12-02");
    const before = { run: await stored(page, "lastbreath.run"), balance: await page.getByTestId("balance").textContent() };

    await play(page).click();
    await expect(page.locator("footer").getByRole("button", { name: "New run" })).toBeDisabled();
    expect(await stored(page, "lastbreath.run"), "nothing is bet when the dive starts").toEqual(before.run);
    await answer(page, "k", "k");
    expect(await stored(page, "lastbreath.run")).toEqual(before.run);
    await expect(page.getByTestId("balance")).toHaveText(before.balance!);
    await back(page).click();
    await page.reload();
    await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });

    expect(await stored(page, "lastbreath.run")).toEqual(before.run);
    await expect(page.getByTestId("balance")).toHaveText("840.00");
    const log = await stored(page, "lastbreath.log");
    expect(log).toMatchObject({ runs: 2, goals: 1, dives: 60, best: { multiple: 21.65, dive: "Classic Dive", bet: 1 }, last: [] });
    expect(log.dailies).toHaveLength(1);
  });
});

test.describe("one try a day", () => {
  test("the entry shows the result, the streak and that the next dive is tomorrow, and offers no second dive, also after a reload", async ({ page }) => {
    await playDay(page, "2026-12-02", "k", "k");
    await back(page).click();

    await expect(diveButton(page)).toBeFocused();
    await expect(entry(page).getByTestId("daily-result")).toHaveText("9.00× bet · Best call 2 of 2");
    await expect(entry(page).getByTestId("daily-streak")).toHaveText("Streak 1 day. Next dive tomorrow.");
    await expect(entry(page)).toContainText("The award is partly luck. The calls are scored against best play, so the luck of the sea is not in them.");
    await expect(play(page)).toHaveCount(0);
    await expect(copy(page)).toBeVisible();

    await page.reload();
    await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
    await expect(entry(page).getByTestId("daily-result")).toHaveText("9.00× bet · Best call 2 of 2");
    await expect(play(page)).toHaveCount(0);

    // Another day has its own dive, and the day that was played still has none.
    await open(page, "/?day=2026-12-03");
    await expect(play(page)).toBeVisible();
    await open(page, "/?day=2026-12-02");
    await expect(play(page)).toHaveCount(0);
  });

  test("a reload in the middle of the dive spends it, and the entry says it was left, with no result to copy", async ({ page }) => {
    await open(page, "/?day=2026-12-02");
    await play(page).click();
    await expect(offer(page)).toBeVisible({ timeout: 30_000 });
    expect((await stored(page, "lastbreath.log")).dailies).toMatchObject([{ day: "2026-12-02", left: true, multiple: 0, offers: 0, right: 0, streak: 1 }]);

    await page.reload();
    await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });

    await expect(entry(page).getByTestId("daily-result")).toHaveText("You left it before the end.");
    await expect(entry(page).getByTestId("daily-streak")).toHaveText("Streak 1 day. Next dive tomorrow.");
    await expect(play(page)).toHaveCount(0);
    await expect(copy(page)).toHaveCount(0);
    await expect(page.getByTestId("balance")).toHaveText("1,000.00");
    expect(await stored(page, "lastbreath.run"), "no run was started, so none was saved").toBeNull();

    await logButton(page).click();
    await expect(logDialog(page).getByTestId("log-day")).toHaveText(/Left before the end/);
    await expect(logDialog(page).getByTestId("log-daily-best")).toHaveText("None");
  });
});

test.describe("the streak and the log", () => {
  test("the streak runs on across the end of a month, and is counted in the log", async ({ page }) => {
    await startWith(page, { "lastbreath.log": logWith(played("2026-11-30", 2), played("2026-11-29", 1)) });
    await playDay(page, "2026-12-01", "k");
    await back(page).click();
    await expect(entry(page).getByTestId("daily-streak")).toHaveText("Streak 3 days. Next dive tomorrow.");

    await playDay(page, "2026-12-02", "k", "k");
    await back(page).click();
    await expect(entry(page).getByTestId("daily-streak")).toHaveText("Streak 4 days. Next dive tomorrow.");

    await logButton(page).click();
    const log = logDialog(page);
    await expect(log.getByTestId("log-streak")).toHaveText("4 days");
    await expect(log.getByTestId("log-day")).toHaveCount(4);
    await expect(log.getByTestId("log-day").nth(0)).toContainText("2 Dec 2026");
    await expect(log.getByTestId("log-day").nth(0)).toContainText("9.00×");
    await expect(log.getByTestId("log-day").nth(0)).toContainText("2 of 2 best");
    await expect(log.getByTestId("log-day").nth(1)).toContainText("0.75×");
    await expect(log.getByTestId("log-day").nth(1)).toContainText("0 of 1 best");
    await expect(log.getByTestId("log-daily-best")).toContainText("9.00×");
    await expect(log.getByTestId("log-daily-best")).toContainText("2 Dec 2026");
  });

  test("the streak runs on across the end of a year", async ({ page }) => {
    await startWith(page, { "lastbreath.log": logWith(played("2026-12-31", 2), played("2026-12-30", 1)) });
    await playDay(page, "2027-01-01", "k", "k");
    await expect(page.getByTestId("calls")).toHaveText("Best call 1 of 2");
    await back(page).click();

    await expect(entry(page).getByTestId("daily-result")).toHaveText("1.25× bet · Best call 1 of 2");
    await expect(entry(page).getByTestId("daily-streak")).toHaveText("Streak 3 days. Next dive tomorrow.");
    await logButton(page).click();
    await expect(logDialog(page).getByTestId("log-streak")).toHaveText("3 days");
    await expect(logDialog(page).getByTestId("log-day").first()).toContainText("1 Jan 2027");
  });

  test("a missed day starts the streak again, and a day with no play before it shows none", async ({ page }) => {
    await startWith(page, { "lastbreath.log": logWith(played("2026-11-28", 5)) });
    await open(page, "/?day=2026-12-02");
    await expect(entry(page).getByTestId("daily-streak")).toHaveCount(0);

    await play(page).click();
    await answer(page, "k", "k");
    await back(page).click();

    await expect(entry(page).getByTestId("daily-streak")).toHaveText("Streak 1 day. Next dive tomorrow.");
  });

  test("a log saved before there was a daily loads whole, and the daily is added to it", async ({ page }) => {
    const old = { runs: 4, goals: 1, dives: 120, best: { multiple: 21.65, dive: "Classic Dive", bet: 1 }, last: [] };
    await startWith(page, { "lastbreath.log": old });
    await open(page, "/?day=2026-12-02");
    await logButton(page).click();
    await expect(logDialog(page).getByTestId("log-runs")).toHaveText("4");
    await expect(logDialog(page)).toContainText("No daily dive played yet.");
    await page.keyboard.press("Escape");

    await play(page).click();
    await answer(page, "k", "k");

    await expect(page.getByTestId("balance")).toHaveText("1,000.00");
    expect(await stored(page, "lastbreath.log")).toMatchObject({ runs: 4, goals: 1, dives: 120, dailies: [{ day: "2026-12-02", multiple: 9, offers: 2, right: 2 }] });
  });
});

test.describe("the share line, on the clipboard", () => {
  // Only Chromium lets a test grant a page the right to read the clipboard back.
  test.skip(({ browserName }) => browserName !== "chromium", "only Chromium grants clipboard permissions");
  test.use({ permissions: ["clipboard-read", "clipboard-write"] });

  test("copies one plain line with the page address, built from where the page is, and says Copied", async ({ page }) => {
    await open(page, "/last-breath/?day=2026-12-05&seed=7");
    await play(page).click();
    await answer(page, "k");
    await back(page).click();

    await copy(page).click();

    const expected = `Last Breath daily, 5 Dec 2026: 1.50× bet, best call 1 of 1. ${new URL(page.url()).origin}/last-breath/`;
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(expected);
    await expect(page.getByRole("status")).toHaveText("Copied");
    await expect(copy(page)).toHaveText("Copied");
    await expect(copy(page)).toHaveText("Copy result", { timeout: 5000 });
    await expect(page.getByRole("status")).toHaveText("");
  });
});

test.describe("the share line", () => {
  test("falls back to a selected field where the clipboard is not offered", async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(navigator, "clipboard", { value: undefined });
      document.execCommand = () => {
        (window as any).copiedText = (document.activeElement as HTMLTextAreaElement).value;
        return true;
      };
    });
    await playDay(page, "2026-12-05", "k");
    await back(page).click();

    // From the keyboard, so the button has focus in every engine: a click in WebKit focuses nothing, as in Safari.
    await copy(page).focus();
    await page.keyboard.press("Enter");

    await expect(page.getByRole("status")).toHaveText("Copied");
    expect(await page.evaluate(() => (window as any).copiedText)).toBe(`Last Breath daily, 5 Dec 2026: 1.50× bet, best call 1 of 1. ${new URL(page.url()).origin}/`);
    await expect(copy(page)).toBeFocused();
  });

  test("says so when nothing can copy, and offers no line before there is a result", async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(navigator, "clipboard", { value: undefined });
      document.execCommand = () => false;
    });
    await open(page, "/?day=2026-12-05");
    await expect(copy(page)).toHaveCount(0);
    await play(page).click();
    await expect(copy(page)).toHaveCount(0);
    await answer(page, "k");
    await back(page).click();

    await copy(page).click();

    await expect(page.getByRole("status")).toHaveText("Could not copy the result");
  });
});

test.describe("the keyboard and reduced motion", () => {
  test.use({ contextOptions: { reducedMotion: "reduce" } });

  test("Tab reaches Play, J and K answer, and focus comes back to Dive", async ({ page }) => {
    await watchAnimations(page);
    await open(page, "/?day=2026-12-06");
    await tabTo(page, play(page));
    await page.keyboard.press("Enter");

    await expect(offer(page)).toBeVisible({ timeout: 30_000 });
    await page.keyboard.press("j");
    await expect(offer(page)).toHaveCount(0);
    await expect(offer(page)).toBeVisible({ timeout: 30_000 });
    await page.keyboard.press("k");
    await expect(summary(page)).toBeVisible({ timeout: 30_000 });
    await expect(summary(page)).toBeFocused();
    await expect(page.getByTestId("calls")).toHaveText("Best call 2 of 2");

    await tabTo(page, back(page));
    await page.keyboard.press("Enter");
    await expect(diveButton(page)).toBeFocused();
    await copy(page).click();
    await expect(page.getByRole("status")).toHaveText("Copied");
    expect(await sawAnimation(page), "nothing moves with reduced motion").toBe(false);
  });
});

for (const viewport of [{ width: 1280, height: 800 }, { width: 390, height: 844 }, { width: 844, height: 390 }, { width: 667, height: 375 }]) {
  test.describe(`at ${viewport.width} by ${viewport.height}`, () => {
    test.use({ viewport });

    for (const state of ["before", "after", "left"] as const) {
      test(`the entry ${state === "before" ? "to play" : state === "after" ? "with its result" : "of a dive that was left"} is inside the page, clear of the cards, and Dive and the bets stay in view`, async ({ page }) => {
        await page.emulateMedia({ reducedMotion: "reduce" });
        await startWith(page, { "lastbreath.log": logWith(played("2026-12-01", 2)) });
        await open(page, "/?day=2026-12-02");
        if (state !== "before") {
          await play(page).click();
          if (state === "after") {
            await answer(page, "k", "k");
            await back(page).click();
          } else {
            // A reload in the middle of a dive is what leaves one.
            await expect(offer(page)).toBeVisible({ timeout: 30_000 });
            await page.reload();
            await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
          }
        }
        // Reduced motion only sped up the play. The footer is taller with it, so the fit is read as a player who has no such setting sees it.
        await page.emulateMedia({ reducedMotion: "no-preference" });
        await page.reload();
        await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
        await expect(entry(page)).toBeVisible();

        const found = await page.evaluate(() => {
          const box = (selector: string) => document.querySelector(selector)!.getBoundingClientRect();
          const main = document.querySelector("main")!;
          return {
            entry: box(".daily"),
            card: box(".card"),
            dive: box("button.dive"),
            bets: box(".chips"),
            stake: box(".stake"),
            scrollWidth: document.documentElement.scrollWidth,
            scrollHeight: document.documentElement.scrollHeight,
            innerHeight,
            mainOverflow: main.scrollHeight - main.clientHeight,
          };
        });
        expect(found.entry.left).toBeGreaterThanOrEqual(0);
        expect(found.entry.right).toBeLessThanOrEqual(viewport.width);
        expect(found.scrollWidth, "no sideways scroll").toBeLessThanOrEqual(viewport.width);
        expect(found.scrollHeight, "the page does not scroll").toBeLessThanOrEqual(found.innerHeight);
        expect(found.entry.bottom, "the entry is above the cards").toBeLessThanOrEqual(found.card.top + 1);
        expect(found.entry.bottom, "the entry is above the bet bar").toBeLessThanOrEqual(found.stake.top);
        for (const part of [found.dive, found.bets]) {
          expect(part.top).toBeGreaterThanOrEqual(0);
          expect(part.bottom).toBeLessThanOrEqual(found.innerHeight);
          expect(part.right).toBeLessThanOrEqual(viewport.width);
        }
        expect(found.mainOverflow, "the selection fits between the header and the footer").toBeLessThanOrEqual(1);
      });
    }
  });
}
