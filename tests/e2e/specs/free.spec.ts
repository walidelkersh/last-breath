import { expect, test, type Page } from "@playwright/test";
import { atRest, balance, diveButton, mathsSwitch, offer, open, sawAnimation, summary, tabTo, watchAnimations } from "./play";

// Seeds of Free Dive, found with the lab (play --dive free --seed N --policy naive, or always for the round after a jettison):
//  9  a 0.25 crate lands in column 4, row 3 on spin 1, two dead spins follow, and the last breath asks about it. Keeping it ends the round at 0.25 on
//     spin 4. Jettisoning it starts the board again: a dead spin 4, a 0.25 crate in column 2, row 1 on spin 5, and a second offer after spin 7, which
//     ends the round at 0.25 when it is kept.
//  8  a 1.00 crate lands in column 2, row 3 on spin 2 and the last breath after spin 4 asks about it.
//  866 a 0.50 crate in column 3, row 1 and a Mini in column 4, row 2 land on spin 1. The last breath asks about the crate. A jettison leaves the Mini,
//     and the round ends at 5.00.
//  911 a Mini lands on spin 2, and a board of only a jackpot coin gets no offer. The round ends at 5.00 on spin 5.
//  2  nothing lands in three spins, so the round never asks.
// The values at an offer come from the report of the solver, reports/solve-free.json: one 0.25 crate with two jettisons left is worth 0.384 kept and
// 0.479 jettisoned, a 1.00 crate 0.373 kept and minus 0.271 jettisoned, and a 0.25 crate with one jettison left 0.374 and 0.457.

const question = "Last breath. Drop your 0.25 crate (column 4, row 3) for one more breath?";
const jettison = (page: Page) => page.getByRole("button", { name: "Jettison", exact: true });
const keep = (page: Page) => page.getByRole("button", { name: "Keep", exact: true });
const skip = (page: Page) => page.getByRole("button", { name: "Skip" });
const announcement = (page: Page) => page.locator("[aria-live]");
const tile = (page: Page, index: number) => page.locator(".tile").nth(index);
const advice = (page: Page) => page.getByTestId("advice");
const adviceBox = (page: Page) => page.getByLabel("Show solver advice");
const stored = (page: Page, key: string) => page.evaluate((name) => localStorage.getItem(name), key);

async function startFree(page: Page, seed: number, options: { maths?: boolean } = {}) {
  await open(page, `/?seed=${seed}`, options);
  await page.keyboard.press("4");
  await diveButton(page).click();
}

async function atOffer(page: Page, seed = 9, options: { maths?: boolean } = {}) {
  await startFree(page, seed, options);
  await expect(offer(page)).toBeVisible({ timeout: 20_000 });
}

test.describe("the dive cards", () => {
  test("keys 1 to 4 choose the four dives, and the list of keys says so", async ({ page }) => {
    await open(page);
    await expect(page.locator(".card")).toHaveCount(4);

    for (const [key, name] of [["1", "Classic Dive"], ["2", "Drift Dive"], ["3", "Tank Dive"], ["4", "Free Dive"]]) {
      await page.keyboard.press(key);
      await expect(page.getByRole("radio", { name })).toBeChecked();
    }
    await page.keyboard.press("5");
    await expect(page.getByRole("radio", { name: "Free Dive" })).toBeChecked();

    await page.locator("details.keys summary").click();
    await expect(page.locator("details.keys p")).toContainText("1 to 4 choose a dive");
    await expect(page.locator("details.keys p")).toContainText("J jettisons it and K keeps it");
  });

  test("the card of Free Dive is one plain line in the player view, and gives both returns in the maths view", async ({ page }) => {
    await open(page);
    const card = page.locator(".card", { has: page.getByText("Free Dive", { exact: true }) });

    await expect(card.locator(".rule")).toHaveText("On the last breath, drop a crate for one more.");
    await expect(card).not.toContainText("%");
    await expect(card.locator(".facts")).toHaveCount(0);

    await mathsSwitch(page).click();
    await expect(card.locator(".rule")).toContainText("you may drop your cheapest crate for one more breath, twice a round");
    await expect(card.locator(".facts")).toContainText("96.00% with best play · 91.80% if you never jettison");
    await expect(card.locator(".facts")).toContainText("50.87%");
    await expect(card.locator(".facts")).toContainText("about 7 spins");
    await expect(card.locator(".waves")).toContainText("low to medium");
    for (const other of ["Classic Dive", "Drift Dive", "Tank Dive"]) {
      const facts = page.locator(".card", { has: page.getByText(other, { exact: true }) }).locator(".facts");
      await expect(facts).toContainText("96.00%");
      await expect(facts).not.toContainText("best play");
    }
  });

  for (const { where, viewport, columns } of [
    { where: "at 1280 wide", viewport: { width: 1280, height: 800 }, columns: 4 },
    { where: "at 1920 wide", viewport: { width: 1920, height: 1080 }, columns: 4 },
    { where: "on a tablet", viewport: { width: 800, height: 1000 }, columns: 2 },
    { where: "on a phone", viewport: { width: 390, height: 844 }, columns: 1 },
  ]) {
    for (const maths of [false, true]) {
      test(`four cards lie in ${columns} ${columns === 1 ? "column" : "columns"} ${where} in the ${maths ? "maths" : "player"} view, inside the page and clear of each other`, async ({ page }) => {
        await page.setViewportSize(viewport);
        await open(page, "/", { maths });

        const found = await page.evaluate(() => {
          const boxes = [...document.querySelectorAll(".card .card-body")].map((element) => element.getBoundingClientRect());
          return { boxes: boxes.map((box) => ({ left: box.left, right: box.right, top: box.top, bottom: box.bottom })), scrollWidth: document.documentElement.scrollWidth, scrollHeight: document.documentElement.scrollHeight, innerHeight };
        });
        expect(found.boxes).toHaveLength(4);
        expect(new Set(found.boxes.map((box) => Math.round(box.left))).size).toBe(columns);
        for (const box of found.boxes) {
          expect(box.left).toBeGreaterThanOrEqual(0);
          expect(box.right).toBeLessThanOrEqual(viewport.width);
        }
        for (let i = 0; i < 4; i++) for (let j = i + 1; j < 4; j++) {
          const a = found.boxes[i], b = found.boxes[j];
          expect(a.right <= b.left + 1 || b.right <= a.left + 1 || a.bottom <= b.top + 1 || b.bottom <= a.top + 1, `cards ${i} and ${j} do not overlap`).toBe(true);
        }
        expect(found.scrollWidth).toBeLessThanOrEqual(viewport.width);
        expect(found.scrollHeight, "the page does not scroll").toBeLessThanOrEqual(found.innerHeight);
      });
    }
  }
});

test.describe("the offer", () => {
  test("at the last breath a panel opens under the board with the lowest crate outlined, and Keep has focus", async ({ page }) => {
    await open(page, "/?seed=9");
    await page.keyboard.press("4");
    await diveButton(page).click();
    await expect(page.locator(".board")).toBeVisible();
    const before = await page.locator(".board").boundingBox();
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });

    await expect(page.locator(".offer-text")).toHaveText(question);
    await expect(announcement(page)).toContainText(question);
    await expect(announcement(page)).toContainText("J jettisons, K keeps.");
    await expect(page.locator(".tile.offered")).toHaveCount(1);
    await expect(tile(page, 11)).toHaveClass(/offered/);
    await expect(tile(page, 11)).toHaveAccessibleName(/^Column 4, row 3: Crate, 0\.25 credits, 0\.25 times the bet\. Up for jettison$/);
    await expect(keep(page)).toBeFocused();
    await expect(jettison(page)).toBeVisible();

    // Not a modal: the board is whole above the panel, nothing is a dialog, and the board did not move for it.
    expect(await page.locator("dialog[open]").count()).toBe(0);
    const board = (await page.locator(".board").boundingBox())!;
    const panel = (await offer(page).boundingBox())!;
    expect(panel.y).toBeGreaterThanOrEqual(board.y + board.height - 1);
    expect(board).toEqual(before);
    expect(await page.evaluate(() => document.documentElement.scrollHeight)).toBeLessThanOrEqual(800);
  });

  test("J jettisons the crate, which leaves its cell, and the jettisons left are one fewer", async ({ page }) => {
    await atOffer(page);
    await expect(page.locator(".jettison-pip")).toHaveCount(2);
    await expect(page.locator(".jettison-pip.spent")).toHaveCount(0);

    await page.keyboard.press("j");

    await expect(offer(page)).toHaveCount(0);
    await expect(page.locator(".tile.offered")).toHaveCount(0);
    await expect(announcement(page)).toContainText("Spin 4. Jettisoned a crate worth 0.25 credits from column 4, row 3. Nothing landed. Board 0.00 credits. Oxygen 1 of 3. Last breath. Jettisons left 1.");
    await expect(tile(page, 11)).toHaveClass(/tile-empty/);
    await expect(page.locator(".jettison-pip.spent")).toHaveCount(1);

    // The board starts again, and the next crate is asked about in its turn.
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });
    await expect(page.locator(".offer-text")).toHaveText("Last breath. Drop your 0.25 crate (column 2, row 1) for one more breath?");
    await expect(tile(page, 3)).toHaveClass(/offered/);
    await expect(tile(page, 11)).toHaveClass(/tile-empty/);
    await page.keyboard.press("k");

    await expect(summary(page)).toBeVisible({ timeout: 20_000 });
    await expect(page.getByTestId("win")).toHaveText("0.25");
    await expect(announcement(page)).toContainText("1 crate jettisoned this round.");
  });

  test("the Jettison button does the same as J, and the crate sinks out of its cell for a beat", async ({ page }) => {
    await atOffer(page);

    await jettison(page).click();

    await expect(tile(page, 11).locator(".coin.anim-out")).toHaveCount(1);
    await expect(page.locator(".jettison-pip.spent")).toHaveCount(1);
    await expect(tile(page, 11).locator(".coin")).toHaveCount(0);
  });

  test("K keeps the crate, and the round ends with it", async ({ page }) => {
    await atOffer(page);
    const before = await balance(page);

    await page.keyboard.press("k");

    await expect(summary(page)).toBeVisible({ timeout: 10_000 });
    await expect(page.getByTestId("win")).toHaveText("0.25");
    await expect(announcement(page)).not.toContainText("jettisoned");
    await expect(tile(page, 11)).toHaveClass(/tile-crate/);
    await expect(page.locator(".jettison-pip.spent")).toHaveCount(0);
    expect(before).toBe(99_900);
    expect(await balance(page)).toBe(99_925);
  });

  test("Enter keeps the crate, so it never throws one away", async ({ page }) => {
    await atOffer(page);
    await expect(keep(page)).toBeFocused();

    await page.keyboard.press("Enter");

    await expect(summary(page)).toBeVisible({ timeout: 10_000 });
    await expect(page.getByTestId("win")).toHaveText("0.25");
    await expect(announcement(page)).not.toContainText("jettisoned");
  });

  test("focus goes back to Skip once the offer is answered", async ({ page }) => {
    await atOffer(page);
    await page.keyboard.press("j");

    await expect(offer(page)).toHaveCount(0);
    await expect(skip(page)).toBeFocused();
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });
    await expect(keep(page)).toBeFocused();
  });

  test("Skip plays on to the offer and stops there, and S at the offer does not answer it", async ({ page }) => {
    await startFree(page, 9);
    await page.keyboard.press("s");

    await expect(offer(page)).toBeVisible({ timeout: 1_500 });
    await expect(summary(page)).toHaveCount(0);
    await expect(keep(page)).toBeFocused();

    await page.keyboard.press("s");
    await page.keyboard.press("s");
    await page.waitForTimeout(500);
    await expect(offer(page)).toBeVisible();
    await expect(page.locator(".jettison-pip.spent")).toHaveCount(0);
    await expect(summary(page)).toHaveCount(0);

    await page.keyboard.press("k");
    await expect(summary(page)).toBeVisible({ timeout: 10_000 });
    await expect(announcement(page)).toHaveText(/^Round over after 4 spins\./);
  });

  test("there is no timeout: the offer waits for the player", async ({ page }) => {
    test.setTimeout(30_000);
    await atOffer(page);

    await page.waitForTimeout(6_000);

    await expect(offer(page)).toBeVisible();
    await expect(summary(page)).toHaveCount(0);
    await expect(page.locator(".jettison-pip.spent")).toHaveCount(0);
    await expect(keep(page)).toBeFocused();
  });

  test("a round that never asks plays out by itself", async ({ page }) => {
    await page.addInitScript(() => {
      (window as any).sawOffer = false;
      new MutationObserver(() => {
        if (document.querySelector(".offer")) (window as any).sawOffer = true;
      }).observe(document, { subtree: true, childList: true, attributes: true });
    });
    await startFree(page, 2);

    await expect(summary(page)).toBeVisible({ timeout: 20_000 });
    await expect(page.getByText("Surfaced with nothing")).toBeVisible();
    expect(await page.evaluate(() => (window as any).sawOffer)).toBe(false);
  });

  test("an offer that is left open and a reload forfeit the round like any other", async ({ page }) => {
    await atOffer(page);
    expect(JSON.parse((await stored(page, "lastbreath.run"))!)).toMatchObject({ balance: 999, pending: 1 });

    await page.reload();
    await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });

    await expect(page.getByTestId("balance")).toHaveText("999.00");
    expect(JSON.parse((await stored(page, "lastbreath.run"))!)).toMatchObject({ balance: 999, pending: 0, dives: 1, bet: 1, returned: 0 });
    await expect(offer(page)).toHaveCount(0);
  });

  test("a keyboard-only round runs from the card to the result", async ({ page }) => {
    await open(page, "/?seed=9");
    await page.keyboard.press("4");
    await expect(page.getByRole("radio", { name: "Free Dive" })).toBeChecked();
    await tabTo(page, diveButton(page));
    await page.keyboard.press("Enter");
    await expect(skip(page)).toBeFocused();

    await expect(offer(page)).toBeVisible({ timeout: 20_000 });
    await expect(keep(page)).toBeFocused();
    await page.keyboard.press("Shift+Tab");
    await expect(jettison(page)).toBeFocused();
    await page.keyboard.press("Tab");
    await expect(keep(page)).toBeFocused();
    await page.keyboard.press("Space");

    await expect(summary(page)).toBeFocused({ timeout: 10_000 });
    await expect(page.getByTestId("win")).toHaveText("0.25");
    await page.keyboard.press("Tab");
    await expect(page.getByRole("button", { name: "Dive again" })).toBeFocused();
  });

  test("a bet of 4.00 names the crate in credits at that bet", async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("lastbreath.bet", "4"));
    await atOffer(page);

    await expect(page.locator(".offer-text")).toHaveText("Last breath. Drop your 1.00 crate (column 4, row 3) for one more breath?");
  });
});

test.describe("solver advice", () => {
  test("it is off by default, and in the player view there is no checkbox for it", async ({ page }) => {
    await open(page);
    await expect(adviceBox(page)).toHaveCount(0);

    await mathsSwitch(page).click();
    await expect(adviceBox(page)).toBeVisible();
    await expect(adviceBox(page)).not.toBeChecked();
    expect(await stored(page, "lastbreath.advice")).toBeNull();
  });

  test("with it off the offer shows no values and no recommendation in the maths view", async ({ page }) => {
    await atOffer(page, 9, { maths: true });

    await expect(advice(page)).toHaveCount(0);
    await expect(page.getByTestId("recommended")).toHaveCount(0);
    await expect(offer(page)).not.toContainText("Keep:");
  });

  test("with it on but the maths view off the offer is clean, because the advice belongs to the maths view", async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("lastbreath.advice", "1"));
    await atOffer(page, 9);

    await expect(advice(page)).toHaveCount(0);
    await expect(page.getByTestId("recommended")).toHaveCount(0);
    await expect(offer(page)).not.toContainText("Keep:");
    await expect(offer(page)).not.toContainText("Recommended");
  });

  test("with it on in the maths view the offer shows both values and recommends the better answer", async ({ page }) => {
    await open(page, "/?seed=9", { maths: true });
    await adviceBox(page).check();
    await page.keyboard.press("4");
    await diveButton(page).click();
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });

    await expect(advice(page)).toHaveText("Keep: +0.384 · Jettison: +0.479 in bets");
    await expect(page.getByTestId("recommended")).toHaveCount(1);
    await expect(page.locator(".choice", { has: jettison(page) }).getByTestId("recommended")).toHaveText("Recommended");
    await expect(page.locator(".choice", { has: keep(page) }).getByTestId("recommended")).toHaveCount(0);
    await expect(announcement(page)).toContainText("Recommended: jettison. Keep: +0.384 · Jettison: +0.479 bets.");
    await expect(keep(page)).toBeFocused();

    // The better answer is only a label. Nothing is answered for the player.
    await page.waitForTimeout(500);
    await expect(offer(page)).toBeVisible();

    await page.keyboard.press("j");
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });
    await expect(advice(page)).toHaveText("Keep: +0.374 · Jettison: +0.457 in bets");
  });

  test("a crate worth more than the breath is recommended to keep, and a value below zero has a minus sign", async ({ page }) => {
    await open(page, "/?seed=8", { maths: true });
    await adviceBox(page).check();
    await page.keyboard.press("4");
    await diveButton(page).click();
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });

    await expect(page.locator(".offer-text")).toHaveText("Last breath. Drop your 1.00 crate (column 2, row 3) for one more breath?");
    await expect(advice(page)).toHaveText("Keep: +0.373 · Jettison: −0.271 in bets");
    await expect(page.locator(".choice", { has: keep(page) }).getByTestId("recommended")).toHaveText("Recommended");
    await expect(page.locator(".choice", { has: jettison(page) }).getByTestId("recommended")).toHaveCount(0);
  });

  test("it is remembered after a reload, and kept but not shown when the maths view is off", async ({ page }) => {
    await open(page, "/", { maths: true });
    await adviceBox(page).check();
    expect(await stored(page, "lastbreath.advice")).toBe("1");

    await page.reload();
    await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
    await expect(adviceBox(page)).toBeChecked();

    await mathsSwitch(page).click();
    await expect(adviceBox(page)).toHaveCount(0);
    expect(await stored(page, "lastbreath.advice")).toBe("1");
    await mathsSwitch(page).click();
    await expect(adviceBox(page)).toBeChecked();

    await adviceBox(page).uncheck();
    await page.reload();
    await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
    await expect(adviceBox(page)).not.toBeChecked();
  });

  test("turning it on in the middle of a round shows it at the next offer, and the page never stops for it", async ({ page }) => {
    await open(page, "/?seed=9", { maths: true });
    await page.keyboard.press("4");
    await diveButton(page).click();
    await expect(page.getByRole("button", { name: "Skip" })).toBeVisible();
    await adviceBox(page).check();

    await expect(offer(page)).toBeVisible({ timeout: 20_000 });
    await expect(advice(page)).toHaveText("Keep: +0.384 · Jettison: +0.479 in bets");
  });
});

test.describe("the result and the other places that read an award law", () => {
  test("the result plate of Free Dive has no odds line, and the plate is whole", async ({ page }) => {
    await atOffer(page, 9, { maths: true });
    await page.keyboard.press("k");

    await expect(summary(page)).toBeVisible({ timeout: 10_000 });
    await expect(page.locator(".odds")).toHaveCount(0);
    await expect(page.locator(".plate-times")).toHaveText("Returned 0.25 of your 1.00 bet");
    await expect(page.locator(".session .note")).toHaveText("The Free Dive returns 96.00% with best play and 91.80% if you never jettison, over millions of rounds. A short session says little.");
    await atRest(page);
    const plate = await page.locator(".result-plate").evaluate((element) => {
      const box = element.getBoundingClientRect();
      const inside = [...element.querySelectorAll(".summary, .actions button")].every((child) => {
        const rect = child.getBoundingClientRect();
        return rect.left >= box.left - 1 && rect.right <= box.right + 1 && rect.top >= box.top - 1 && rect.bottom <= box.bottom + 1;
      });
      return { clipped: element.scrollHeight > element.clientHeight + 1 || element.scrollWidth > element.clientWidth + 1, inside };
    });
    expect(plate).toEqual({ clipped: false, inside: true });
    await expect(page.getByRole("button", { name: "Dive again" })).toBeVisible();
    await expect(page.locator("#blazor-error-ui")).toBeHidden();
  });

  test("a round of Free Dive that pays nothing has no odds line either, and says so on the plate", async ({ page }) => {
    await startFree(page, 2, { maths: true });

    await expect(summary(page)).toBeVisible({ timeout: 20_000 });
    await expect(page.locator(".odds")).toHaveCount(0);
    await expect(page.getByText("Surfaced with nothing")).toBeVisible();
  });

  test("the odds line of the other dives is still there in the maths view", async ({ page }) => {
    await open(page, "/?seed=1", { maths: true });
    await diveButton(page).click();
    await page.keyboard.press("s");

    await expect(summary(page)).toBeVisible();
    await expect(page.locator(".odds")).toBeVisible();
  });

  test("the Math panel gives the four ways of answering the offers of Free Dive, from the report", async ({ page }) => {
    await open(page, "/", { maths: true });
    await page.keyboard.press("m");

    const dialog = page.getByRole("dialog", { name: "Math" });
    await expect(dialog.getByRole("columnheader", { name: /Free Dive best play/ })).toBeVisible();
    const table = dialog.getByTestId("policies");
    await expect(table.getByRole("columnheader")).toHaveText(["Best play", "Cheapest crate", "Never jettison", "Always jettison"]);
    await expect(dialog.getByTestId("policy-rtp").getByRole("cell")).toHaveText(["95.9963%", "95.5602%", "91.8038%", "83.0151%"]);
    await expect(table.getByRole("row", { name: /Jettisons a round/ }).getByRole("cell")).toHaveText(["0.73", "0.84", "0.00", "1.11"]);
    await expect(table.getByRole("row", { name: /Offers kept/ }).getByRole("cell")).toHaveText(["34.1%", "25.9%", "100.0%", "0.0%"]);
  });

  test("the log has a row for Free Dive with a dash for each coin and the Grand from the report", async ({ page }) => {
    await open(page);
    await page.getByRole("button", { name: "Log", exact: true }).click();

    const log = page.getByRole("dialog", { name: "Log" });
    for (const name of ["Mini", "Minor", "Major"]) await expect(log.getByTestId(`find-Free-${name}`)).toHaveText("Not found. —");
    await expect(log.getByTestId("find-Free-Grand")).toHaveText("Not found. 1 in 2,624,299 dives");
  });

  test("a Free Dive round that lands a Mini shows it as a new find and records it in the log like the other dives", async ({ page }) => {
    await startFree(page, 911);

    await expect(summary(page)).toBeVisible({ timeout: 20_000 });
    await expect(page.getByTestId("win")).toHaveText("5.00");
    await expect(page.getByTestId("new-find")).toHaveText("New find: Mini.");
    await page.getByRole("button", { name: "Log", exact: true }).click();
    await expect(page.getByRole("dialog", { name: "Log" }).getByTestId("find-Free-Mini")).toHaveText("1");
  });

  test("a jackpot coin is never offered, and it stays through a jettison", async ({ page }) => {
    await atOffer(page, 866);

    await expect(page.locator(".offer-text")).toHaveText("Last breath. Drop your 0.50 crate (column 3, row 1) for one more breath?");
    await expect(tile(page, 6)).toHaveClass(/offered/);
    await expect(tile(page, 10)).not.toHaveClass(/offered/);
    await page.keyboard.press("j");

    await expect(summary(page)).toBeVisible({ timeout: 20_000 });
    await expect(page.getByTestId("win")).toHaveText("5.00");
    await expect(tile(page, 10)).toHaveClass(/tile-mini/);
  });
});

test.describe("with reduced motion", () => {
  test.use({ contextOptions: { reducedMotion: "reduce" } });

  test("a jettison shows the crate gone at once, with no animation and the same beat before the spin", async ({ page }) => {
    await watchAnimations(page);
    await atOffer(page);

    await page.keyboard.press("j");

    await expect(tile(page, 11)).toHaveClass(/tile-empty/);
    await expect(page.locator(".anim-out")).toHaveCount(0);
    await expect(page.locator(".jettison-pip.spent")).toHaveCount(1);
    await expect(announcement(page)).toContainText("Jettisoned a crate worth 0.25 credits from column 4, row 3");
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });
    await page.keyboard.press("k");
    await expect(summary(page)).toBeVisible({ timeout: 10_000 });
    expect(await sawAnimation(page)).toBe(false);
  });

  test("the offer outline is still there, and it is a dashed line", async ({ page }) => {
    await atOffer(page);

    const outline = await tile(page, 11).evaluate((element) => getComputedStyle(element).outlineStyle);
    expect(outline).toBe("dashed");
  });
});

test.describe("on a phone on its side", () => {
  for (const viewport of [{ width: 844, height: 390 }, { width: 667, height: 375 }]) {
    test(`at ${viewport.width} by ${viewport.height} the offer stands where the jackpots were, and the board, both buttons and Skip are whole in the player view`, async ({ page }) => {
      await page.setViewportSize(viewport);
      await atOffer(page);

      const found = await page.evaluate(() => {
        const box = (element: Element) => {
          const rect = element.getBoundingClientRect();
          return { left: rect.left, right: rect.right, top: rect.top, bottom: rect.bottom };
        };
        const main = document.querySelector("main")!;
        return {
          board: box(document.querySelector(".board")!),
          offer: box(document.querySelector(".offer")!),
          header: box(document.querySelector("header")!),
          controls: [...document.querySelectorAll(".offer button, .board-foot button")].map(box),
          over: main.scrollHeight - main.clientHeight,
          scrollWidth: document.documentElement.scrollWidth,
          scrollHeight: document.documentElement.scrollHeight,
        };
      });
      expect(found.over, "nothing to scroll").toBeLessThanOrEqual(1);
      expect(found.scrollWidth).toBeLessThanOrEqual(viewport.width);
      expect(found.scrollHeight).toBeLessThanOrEqual(viewport.height);
      expect(found.board.top).toBeGreaterThanOrEqual(found.header.bottom - 1);
      expect(found.offer.top).toBeGreaterThanOrEqual(found.board.bottom - 1);
      expect(found.offer.bottom).toBeLessThanOrEqual(viewport.height);
      expect(found.controls).toHaveLength(3);
      for (const control of found.controls) {
        expect(control.left).toBeGreaterThanOrEqual(0);
        expect(control.right).toBeLessThanOrEqual(viewport.width);
        expect(control.bottom).toBeLessThanOrEqual(viewport.height);
      }
    });
  }
});

test.describe("on a phone", () => {
  test.use({ viewport: { width: 390, height: 844 } });

  test("the offer fits under the board with both buttons and the crate in view, and nothing runs sideways", async ({ page }) => {
    await atOffer(page);

    await expect(keep(page)).toBeFocused();
    const found = await page.evaluate(() => {
      const box = (selector: string) => {
        const rect = document.querySelector(selector)!.getBoundingClientRect();
        return { left: rect.left, right: rect.right, top: rect.top, bottom: rect.bottom };
      };
      const buttons = [...document.querySelectorAll(".offer button")].map((button) => button.getBoundingClientRect());
      return { board: box(".board"), offered: box(".tile.offered"), offer: box(".offer"), buttons, scrollWidth: document.documentElement.scrollWidth, scrollHeight: document.documentElement.scrollHeight, innerHeight, innerWidth };
    });
    expect(found.buttons).toHaveLength(2);
    for (const rect of found.buttons) {
      expect(rect.left).toBeGreaterThanOrEqual(0);
      expect(rect.right).toBeLessThanOrEqual(found.innerWidth);
      expect(rect.bottom).toBeLessThanOrEqual(found.innerHeight);
      expect(rect.height).toBeGreaterThanOrEqual(44);
    }
    expect(found.offered.top).toBeGreaterThanOrEqual(found.board.top);
    expect(found.offer.top).toBeGreaterThanOrEqual(found.board.bottom - 1);
    expect(found.scrollWidth).toBeLessThanOrEqual(found.innerWidth);
    expect(found.scrollHeight).toBeLessThanOrEqual(found.innerHeight);
  });

  test("the offer is answered by tapping, and the result and Dive again are in view", async ({ page }) => {
    await atOffer(page);

    await jettison(page).click();
    await expect(offer(page)).toBeVisible({ timeout: 20_000 });
    await keep(page).click();

    await expect(summary(page)).toBeVisible({ timeout: 10_000 });
    await expect(page.getByTestId("win")).toHaveText("0.25");
    await expect(page.getByRole("button", { name: "Dive again" })).toBeInViewport();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  });
});
