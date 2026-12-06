import { expect, test, type Page } from "@playwright/test";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { balance, chooseBet, diveButton, open, playOut, summary } from "./play";

// In the maths view the selection says how likely a run is to reach 2,000.00 from the balance if the chosen bet is kept on the chosen dive, and
// each bet chip has that chance under it. The expected figures are worked out here from reports/goal.json, the same way the page reads them:
// the tenths of a percent at a balance of one bet, then one tenth more at each step up, where a step is in twentieths of the bet.

type Table = { first: number; steps: number[] };
const report = JSON.parse(readFileSync(join(__dirname, "..", "..", "..", "reports", "goal.json"), "utf8"));
const bets = ["0.20", "0.40", "1.00", "2.00", "4.00", "10.00"];
const names: Record<string, string> = { Classic: "classic", Drift: "static", Tank: "tank" };

function chance(dive: string, bet: string, cents: number, brief: boolean) {
  const betCents = Math.round(Number(bet) * 100);
  if (cents < betCents) return "0%";
  const table: Table = report.dives.find((entry: any) => entry.dive === names[dive]).bets.find((entry: any) => Math.round(entry.bet * 100) === betCents).tenths;
  const units = Math.floor((cents * 20) / betCents);
  let at = 20;
  let tenths = table.first;
  for (const step of table.steps) {
    at += step;
    if (at > units) break;
    tenths++;
  }
  return tenths > 0 ? `${(tenths / 10).toFixed(1)}%` : brief ? "<0.1%" : "under 0.1%";
}

const line = (page: Page) => page.locator("#goal-odds");
const chips = (page: Page) => page.getByTestId("chip-odds");
const sentence = (dive: string, bet: string, cents: number) => `Keeping ${bet} on ${dive}, ${chance(dive, bet, cents, false)} of runs from here reach 2,000.00.`;
const row = (dive: string, cents: number) => bets.map((bet) => chance(dive, bet, cents, true));

// A run that has come to this balance from 1,000.00 in 100 dives, with no more bet than 10.00 a dive.
async function startWith(page: Page, cents: number) {
  const bet = cents >= 100_000 ? 100 : 1000 - cents / 100;
  const run = { balance: cents / 100, dives: 100, bet, returned: cents / 100 - 1000 + bet, best: null, pending: 0, end: "None", newBest: false };
  await page.addInitScript((entry) => {
    if (localStorage.getItem("lastbreath.run") === null) localStorage.setItem("lastbreath.run", JSON.stringify(entry));
  }, run);
}

test("from 1,000.00 the line and the chips give the chance of the report, which on Classic is not larger for every larger bet", async ({ page }) => {
  await open(page, "/", { maths: true });

  await expect(line(page)).toHaveText(sentence("Classic", "1.00", 100_000));
  await expect(chips(page)).toHaveText(row("Classic", 100_000));
  await expect(chips(page)).toHaveText(["0.1%", "2.3%", "14.0%", "19.2%", "12.8%", "19.2%"]);
  // The chip keeps its name, and the line describes it, so a screen reader hears the chance with the bet.
  const radio = page.getByRole("radio", { name: "1.00", exact: true });
  await expect(radio).toHaveAccessibleDescription(sentence("Classic", "1.00", 100_000));
});

test("the line and the chips follow the dive and the bet", async ({ page }) => {
  await open(page, "/", { maths: true });

  await page.keyboard.press("3");
  await expect(chips(page)).toHaveText(row("Tank", 100_000));
  await expect(line(page)).toHaveText(sentence("Tank", "1.00", 100_000));
  await chooseBet(page, "4.00");
  await expect(line(page)).toHaveText(sentence("Tank", "4.00", 100_000));
  await page.keyboard.press("2");
  await expect(line(page)).toHaveText(sentence("Drift", "4.00", 100_000));
  await expect(chips(page)).toHaveText(row("Drift", 100_000));
  await chooseBet(page, "0.20");
  await expect(line(page)).toHaveText("Keeping 0.20 on Drift, under 0.1% of runs from here reach 2,000.00.");
});

test("the line follows the balance, from a run stored near the goal and after a round", async ({ page }) => {
  await startWith(page, 190_000);
  await open(page, "/?seed=154", { maths: true });
  await expect(line(page)).toHaveText(sentence("Classic", "1.00", 190_000));
  await expect(chips(page)).toHaveText(row("Classic", 190_000));

  // Seed 154 is a Classic round that pays 21.65 times the bet.
  await diveButton(page).click();
  await playOut(page);
  await expect(summary(page)).toBeVisible();
  await page.getByRole("button", { name: "Change dive" }).click();
  const now = await balance(page);
  expect(now).toBe(190_000 - 100 + 2_165);
  await expect(line(page)).toHaveText(sentence("Classic", "1.00", now));
  await expect(chips(page)).toHaveText(row("Classic", now));
});

test("a bet the balance cannot pay has no chance, and the note takes the place of the line", async ({ page }) => {
  await startWith(page, 500);
  await open(page, "/", { maths: true });
  await chooseBet(page, "10.00");

  await expect(page.getByText("Not enough credits for this bet.")).toBeVisible();
  await expect(line(page)).toHaveCount(0);
  await expect(chips(page)).toHaveText(row("Classic", 500));
  await expect(chips(page).nth(5)).toHaveText("0%");
});

test("Free Dive shows a dash under each chip and says that its chance depends on the calls", async ({ page }) => {
  await open(page, "/", { maths: true });
  await page.keyboard.press("4");

  await expect(line(page)).toHaveText("On Free the chance of reaching 2,000.00 depends on your calls.");
  await expect(chips(page)).toHaveText(Array(6).fill("—"));
});

test("the player view has neither the line nor the chances, and its bet chips are as before", async ({ page }) => {
  await open(page);

  await expect(line(page)).toHaveCount(0);
  await expect(chips(page)).toHaveCount(0);
  await expect(page.locator(".chip")).toHaveText(bets);
  expect(await page.locator(".chip input").evaluateAll((inputs) => inputs.filter((input) => input.hasAttribute("aria-describedby")).length)).toBe(0);
});
