import { expect, test, type Page } from "@playwright/test";
import { chooseBet, diveButton, open, summary } from "./play";

// Classic seed 1 pays 2.5 times a bet of 1.00, and seed 2 pays nothing (the same as in session.spec.ts). A page opened with ?seed=N plays seed N first.
// A run is stored under lastbreath.run and the log under lastbreath.log. A test starts a run part way by writing the value before the page loads,
// which is what a visitor's earlier play would have left there, and the guard leaves a value alone on a reload, so that what the page saved is what
// comes back.

const run = (over: object = {}) => ({ balance: 1000, dives: 0, bet: 0, returned: 0, best: null, pending: 0, end: "None", newBest: false, ...over });

async function startWith(page: Page, items: Record<string, object>) {
  await page.addInitScript((entries) => {
    for (const [key, value] of Object.entries(entries)) if (localStorage.getItem(key) === null) localStorage.setItem(key, JSON.stringify(value));
  }, items);
}

const stored = (page: Page, key: string) => page.evaluate((name) => JSON.parse(localStorage.getItem(name) ?? "null"), key);
const balance = (page: Page) => page.getByTestId("balance");
const footer = (page: Page) => page.locator("footer");
const logButton = (page: Page) => footer(page).getByRole("button", { name: "Log", exact: true });
const logDialog = (page: Page) => page.getByRole("dialog", { name: "Log" });
const debrief = (page: Page) => page.locator(".debrief");

async function playRound(page: Page) {
  await diveButton(page).click();
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();
}

async function waitForDebrief(page: Page) {
  await expect(page.getByRole("button", { name: "Start a new run" })).toBeVisible({ timeout: 60_000 });
}

test("the balance survives a reload", async ({ page }) => {
  await open(page, "/?seed=1");
  await playRound(page);
  await expect(balance(page)).toHaveText("1,001.50");

  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });

  await expect(balance(page)).toHaveText("1,001.50");
});

test("a reload in the middle of a round forfeits the bet", async ({ page }) => {
  await open(page, "/?seed=1");
  await diveButton(page).click();
  await expect(page.getByRole("button", { name: "Skip" })).toBeVisible();
  expect(await stored(page, "lastbreath.run")).toMatchObject({ balance: 999, pending: 1 });

  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });

  await expect(balance(page)).toHaveText("999.00");
  expect(await stored(page, "lastbreath.run")).toMatchObject({ balance: 999, pending: 0, dives: 1, bet: 1, returned: 0 });
});

test("going under the smallest bet shows the debrief, and the run is in the log once, also after a reload", async ({ page }) => {
  await startWith(page, { "lastbreath.run": run({ balance: 0.39, dives: 120, bet: 150, returned: 149.2 }) });
  await open(page, "/?seed=2");
  await chooseBet(page, "0.20");
  await playRound(page);
  await expect(summary(page)).toContainText("Surfaced with nothing");
  await expect(balance(page)).toHaveText("0.19");
  await expect(page.getByRole("button", { name: "Dive again" })).toHaveCount(0);

  await page.getByRole("button", { name: "Continue" }).click();

  await expect(page.getByRole("heading", { name: "You are out of credits." })).toBeVisible();
  await expect(diveButton(page)).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Start a new run" })).toBeFocused();
  await expect(debrief(page).getByTestId("debrief-dives")).toHaveText("121");
  // 149.2 returned of 150.2 bet.
  await expect(debrief(page)).toContainText("99.3%");

  await page.reload();
  await waitForDebrief(page);
  await expect(page.getByRole("heading", { name: "You are out of credits." })).toBeVisible();
  await logButton(page).click();
  await expect(logDialog(page).getByTestId("log-runs")).toHaveText("1");
  await expect(logDialog(page).getByTestId("log-goals")).toHaveText("0");
});

test("reaching the goal shows the debrief with the best round, and a new run starts from it", async ({ page }) => {
  await startWith(page, { "lastbreath.run": run({ balance: 1999, dives: 400, bet: 380, returned: 379 }) });
  await open(page, "/?seed=1");
  await playRound(page);
  await expect(balance(page)).toHaveText("2,000.50");
  await expect(page.getByRole("button", { name: "Dive again" })).toHaveCount(0);

  await page.getByRole("button", { name: "Continue" }).click();

  await expect(page.getByRole("heading", { name: "You reached 2,000.00." })).toBeVisible();
  await expect(debrief(page).getByTestId("debrief-dives")).toHaveText("401");
  await expect(debrief(page)).toContainText("100.1%");
  await expect(debrief(page)).toContainText("2.5× bet");
  await expect(debrief(page)).toContainText("Classic Dive. New best.");
  await expect(diveButton(page)).toHaveCount(0);

  await page.getByRole("button", { name: "Start a new run" }).click();
  await expect(balance(page)).toHaveText("1,000.00");
  await expect(diveButton(page)).toBeFocused();
  await expect(debrief(page)).toHaveCount(0);
});

test("New run starts fresh and the run it leaves is not recorded", async ({ page }) => {
  await open(page, "/?seed=1");
  await playRound(page);
  await expect(balance(page)).toHaveText("1,001.50");

  await footer(page).getByRole("button", { name: "New run" }).click();

  await expect(diveButton(page)).toBeVisible();
  await expect(balance(page)).toHaveText("1,000.00");
  expect(await stored(page, "lastbreath.run")).toMatchObject({ balance: 1000, dives: 0, bet: 0, returned: 0, best: null, end: "None" });
  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
  await expect(balance(page)).toHaveText("1,000.00");
  await logButton(page).click();
  await expect(logDialog(page)).toContainText("No run has ended yet.");
});

test("the log keeps the best round across a reload, and Escape closes it and gives focus back", async ({ page }) => {
  await startWith(page, { "lastbreath.run": run({ balance: 1999, dives: 400, bet: 380, returned: 379 }) });
  await open(page, "/?seed=1");
  await playRound(page);
  await page.getByRole("button", { name: "Continue" }).click();
  await waitForDebrief(page);

  await page.reload();
  await waitForDebrief(page);
  await page.getByRole("button", { name: "Start a new run" }).click();
  await logButton(page).click();

  const log = logDialog(page);
  await expect(log).toBeVisible();
  await expect(log.getByTestId("log-runs")).toHaveText("1");
  await expect(log.getByTestId("log-goals")).toHaveText("1");
  await expect(log.getByTestId("log-dives")).toHaveText("401");
  await expect(log.getByTestId("log-best")).toContainText("2.5×");
  await expect(log.getByTestId("log-best")).toContainText("Classic Dive, bet 1.00");
  await expect(log.getByRole("row", { name: /^Goal reached/ })).toContainText("2.5×");

  await page.keyboard.press("Escape");
  await expect(log).toBeHidden();
  await expect(logButton(page)).toBeFocused();
});

for (const [name, balanceNow, valuenow, fill] of [
  ["half way to the goal at the start", 1000, "1000.00", 0.5],
  ["most of the way", 1560.4, "1560.40", 0.7802],
] as const) {
  test(`the goal bar is ${name}`, async ({ page }) => {
    await startWith(page, { "lastbreath.run": run({ balance: balanceNow, dives: 40, bet: 60, returned: 66 }) });
    await open(page);
    const bar = page.getByRole("progressbar", { name: "Progress to the goal" });

    await expect(page.locator(".goal-text")).toHaveText("Goal 2,000.00");
    await expect(bar).toHaveAttribute("aria-valuenow", valuenow);
    const share = await bar.evaluate((track) => track.firstElementChild!.getBoundingClientRect().width / track.clientWidth);
    expect(share).toBeCloseTo(fill, 2);
    expect(await page.locator("header").evaluate((header) => header.getBoundingClientRect().height)).toBeLessThan(80);
  });
}

test("the goal bar is full and no more once the run is past the goal", async ({ page }) => {
  await startWith(page, { "lastbreath.run": run({ balance: 2500, dives: 300, bet: 300, returned: 1800, end: "Goal" }) });
  await page.goto("/");
  await waitForDebrief(page);
  const bar = page.getByRole("progressbar", { name: "Progress to the goal" });

  await expect(bar).toHaveAttribute("aria-valuenow", "2000.00");
  expect(await bar.evaluate((track) => track.firstElementChild!.getBoundingClientRect().width / track.clientWidth)).toBeCloseTo(1, 2);
});

test("stored values that are damaged or cannot come from the game give a fresh run, and the page still plays", async ({ page }) => {
  await page.addInitScript(() => {
    localStorage.setItem("lastbreath.run", '{"balance":-5,"dives":1,"end":"Goal"}');
    localStorage.setItem("lastbreath.log", "{ not json");
  });
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));

  await open(page, "/?seed=1");
  await expect(balance(page)).toHaveText("1,000.00");
  await playRound(page);

  await expect(balance(page)).toHaveText("1,001.50");
  expect(errors).toEqual([]);
});
