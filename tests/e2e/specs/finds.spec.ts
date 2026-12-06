import { expect, test, type Page } from "@playwright/test";
import { atRest, diveButton, open, summary } from "./play";

// A page opened with ?seed=N plays seed N first and N + 1 next. On Classic, seed 185 lands one Mini and nothing else, 154 one Minor and 297 one Major.
// Seed 44486 lands a Mini and a Minor in a round of 25.3 times the bet. Seeds 5375 and 5376 each land one Mini, and seed 3756 lands a Mini on Classic with 3757 landing one on Tank. A find is stored with the log, under
// lastbreath.log, so a test can start from a record by writing it before the page loads.

const logKey = "lastbreath.log";
const ended = { balance: 0.1, dives: 30, bet: 40, returned: 38, best: null, pending: 0, end: "Bust", newBest: false };
const classicMini = { dive: "Classic", name: "Mini", count: 4, first: "2026-12-07T09:30:00+00:00" };

async function startWith(page: Page, log: object) {
  await page.addInitScript(([key, value]) => {
    if (localStorage.getItem(key) === null) localStorage.setItem(key, JSON.stringify(value));
  }, [logKey, log] as const);
}

async function playRound(page: Page) {
  await diveButton(page).click();
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();
}

async function diveAgain(page: Page) {
  await page.getByRole("button", { name: "Dive again" }).click();
  await page.keyboard.press("s");
  await expect(summary(page)).toBeVisible();
}

const newFind = (page: Page) => page.getByTestId("new-find");
const stored = (page: Page) => page.evaluate((key) => JSON.parse(localStorage.getItem(key) ?? "null"), logKey);
const logDialog = (page: Page) => page.getByRole("dialog", { name: "Log" });
const cell = (page: Page, dive: string, name: string) => logDialog(page).getByTestId(`find-${dive}-${name}`);

async function openLog(page: Page) {
  await page.locator("footer").getByRole("button", { name: "Log", exact: true }).click();
  await expect(logDialog(page)).toBeVisible();
}

for (const [seed, name] of [[185, "Mini"], [154, "Minor"], [297, "Major"]] as const) {
  test(`landing a ${name} for the first time on a dive adds one line to the result plate`, async ({ page }) => {
    await open(page, `/?seed=${seed}`);
    await playRound(page);

    await expect(newFind(page)).toHaveText(`New find: ${name}.`);
    await expect(summary(page)).toContainText(`New find: ${name}.`);
  });
}

test("a round without a find has no such line", async ({ page }) => {
  await open(page, "/?seed=1");
  await playRound(page);

  await expect(newFind(page)).toHaveCount(0);
});

test("landing the same find again on the same dive does not show the line, and the count goes up", async ({ page }) => {
  await open(page, "/?seed=5375");
  await playRound(page);
  await expect(newFind(page)).toHaveText("New find: Mini.");
  expect(await stored(page)).toMatchObject({ finds: [{ dive: "Classic", name: "Mini", count: 1 }] });

  await diveAgain(page);

  await expect.poll(async () => (await stored(page)).finds[0].count).toBe(2);
  await expect(newFind(page)).toHaveCount(0);
});

test("a find is recorded when the round settles, so a reload in the middle of a round does not count it", async ({ page }) => {
  await open(page, "/?seed=185");
  await diveButton(page).click();
  await expect(page.getByRole("button", { name: "Skip" })).toBeVisible();

  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
  await openLog(page);

  await expect(cell(page, "Classic", "Mini")).toContainText("1 in 81 dives");
  expect((await stored(page))?.finds ?? []).toEqual([]);
});

test("a round that lands a find and ends the run records both, and the balance is credited", async ({ page }) => {
  await page.addInitScript(() => {
    const run = { balance: 1999, dives: 400, bet: 380, returned: 379, best: null, pending: 0, end: "None", newBest: false };
    if (localStorage.getItem("lastbreath.run") === null) localStorage.setItem("lastbreath.run", JSON.stringify(run));
  });
  await open(page, "/?seed=154");
  await playRound(page);
  await expect(newFind(page)).toHaveText("New find: Minor.");
  await expect(page.getByTestId("balance")).toHaveText("2,019.65");

  await page.reload();
  await expect(page.getByRole("button", { name: "Start a new run" })).toBeVisible({ timeout: 60_000 });
  await openLog(page);

  await expect(logDialog(page).getByTestId("log-runs")).toHaveText("1");
  await expect(cell(page, "Classic", "Minor")).toHaveText("1");
});

test("the same find on another dive is new again", async ({ page }) => {
  await open(page, "/?seed=3756");
  await playRound(page);
  await expect(newFind(page)).toHaveText("New find: Mini.");

  await page.getByRole("button", { name: "Change dive" }).click();
  await expect(diveButton(page)).toBeVisible();
  await page.keyboard.press("3");
  await expect(page.locator(".card input:checked + .card-body")).toContainText("Tank Dive");
  await playRound(page);

  await expect(newFind(page)).toHaveText("New find: Mini.");
  const finds = (await stored(page)).finds;
  expect(finds.map((find: { dive: string }) => find.dive).sort()).toEqual(["Classic", "Tank"]);
});

test("the line is there with reduced motion, and the find is recorded", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await open(page, "/?seed=185");
  await playRound(page);

  await expect(newFind(page)).toBeVisible();
  await expect(newFind(page)).toHaveText("New find: Mini.");
  expect((await stored(page)).finds).toHaveLength(1);
});

test("the grid shows the count of a find after a reload, with the date of the first", async ({ page }) => {
  await open(page, "/?seed=185");
  await playRound(page);

  await page.reload();
  await expect(diveButton(page)).toBeVisible({ timeout: 60_000 });
  await openLog(page);

  await expect(cell(page, "Classic", "Mini")).toHaveText("1");
  await expect(cell(page, "Classic", "Mini")).toHaveAttribute("title", /^First found \d{1,2} [A-Z][a-z]{2} \d{4}$/);
  await expect(cell(page, "Classic", "Minor")).toContainText("1 in 400 dives");
  await expect(cell(page, "Tank", "Mini")).toContainText("1 in 146 dives");
});

test("a find is kept when the run is abandoned with New run", async ({ page }) => {
  await open(page, "/?seed=185");
  await playRound(page);

  await page.locator("footer").getByRole("button", { name: "New run" }).click();
  await page.getByRole("button", { name: "Leave", exact: true }).click();
  await expect(diveButton(page)).toBeVisible();
  await openLog(page);

  await expect(cell(page, "Classic", "Mini")).toHaveText("1");
  await expect(logDialog(page)).toContainText("No run has ended yet.");
});

test("an empty record shows a dim grid with the chance of each find and no error", async ({ page }) => {
  await open(page);
  await openLog(page);
  const log = logDialog(page);

  await expect(log.getByRole("heading", { name: "Finds" })).toBeVisible();
  await expect(log).toContainText("No run has ended yet.");
  await expect(log.getByRole("columnheader")).toHaveText(["Mini", "Minor", "Major", "Grand"]);
  await expect(cell(page, "Classic", "Mini")).toHaveText("Not found. 1 in 81 dives");
  await expect(cell(page, "Classic", "Grand")).toContainText("1 in 32,541 dives");
  await expect(cell(page, "Static", "Major")).toContainText("Not here");
  await expect(log.locator(".find")).toHaveCount(16);
  await expect(log.locator(".find.got")).toHaveCount(0);
  expect(await cell(page, "Classic", "Mini").evaluate((element) => getComputedStyle(element).borderTopStyle)).toBe("dashed");
});

test("the grid has a row for every dive the page offers", async ({ page }) => {
  await open(page);
  const offered = await page.locator(".card").count();
  await openLog(page);

  expect(offered).toBeGreaterThanOrEqual(3);
  await expect(logDialog(page).locator(".finds tbody tr")).toHaveCount(offered);
});

test("a log stored before there were finds keeps its runs and shows the dim grid", async ({ page }) => {
  await startWith(page, { runs: 1, goals: 0, dives: 30, best: null, last: [ended] });
  await open(page);
  await openLog(page);

  await expect(logDialog(page).getByTestId("log-runs")).toHaveText("1");
  await expect(logDialog(page).locator(".find.got")).toHaveCount(0);
  await expect(logDialog(page).locator(".find")).toHaveCount(16);
});

test("a stored count shows in the grid with the date of its first", async ({ page }) => {
  await startWith(page, { runs: 0, goals: 0, dives: 0, best: null, last: [], finds: [classicMini] });
  await open(page);
  await openLog(page);

  await expect(cell(page, "Classic", "Mini")).toHaveText("4");
  await expect(cell(page, "Classic", "Mini")).toHaveAttribute("title", "First found 7 Dec 2026");
  await expect(logDialog(page).locator(".find.got")).toHaveCount(1);
});

test("finds that are damaged or cannot come from the game are dropped, the log stays, and the page still plays", async ({ page }) => {
  const bad = [{ dive: "Moon", name: "Mini", count: 2, first: "2026-12-07T09:30:00+00:00" }];
  await startWith(page, { runs: 1, goals: 0, dives: 30, best: null, last: [ended], finds: bad });
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));

  await open(page, "/?seed=185");
  await openLog(page);
  await expect(logDialog(page).getByTestId("log-runs")).toHaveText("1");
  await expect(logDialog(page).locator(".find.got")).toHaveCount(0);
  await page.keyboard.press("Escape");
  await playRound(page);

  await expect(newFind(page)).toHaveText("New find: Mini.");
  expect(errors).toEqual([]);
});

test("junk in the stored log gives an empty grid and the page still plays", async ({ page }) => {
  await page.addInitScript(([key]) => localStorage.setItem(key, '{"runs":1,"finds":"many"'), [logKey]);
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));

  await open(page, "/?seed=185");
  await playRound(page);

  await expect(newFind(page)).toHaveText("New find: Mini.");
  expect(errors).toEqual([]);
});

// The line is set like the title Big win, in the serif face and bold, and the plate holds it on a phone in either position. Seed 154 pays 21.65 times
// the bet with a Minor, seed 185 a Mini and 5.4 times the bet, which is not a Big win, and seed 44486 two finds with a Big win. A round that ends
// while its coins are still falling in changes the plate, so these read the plate with reduced motion.
for (const viewport of [
  { width: 1280, height: 800 },
  { width: 390, height: 844 },
  { width: 844, height: 390 },
]) {
  for (const [seed, line, bigWin] of [
    [154, "New find: Minor.", true],
    [185, "New find: Mini.", false],
    [44486, "New finds: Mini and Minor.", true],
  ] as const) {
    test(`at ${viewport.width} by ${viewport.height} the line "${line}" is as large as a title and the plate holds it`, async ({ page }) => {
      await page.setViewportSize(viewport);
      await page.emulateMedia({ reducedMotion: "reduce" });
      await open(page, `/?seed=${seed}`);
      await playRound(page);
      await atRest(page);

      await expect(newFind(page)).toHaveText(line);
      const plate = await page.evaluate(() => {
        const box = (selector: string) => document.querySelector(selector)!.getBoundingClientRect();
        const style = (selector: string) => getComputedStyle(document.querySelector(selector)!);
        const foot = document.querySelector(".board-foot")!;
        const main = document.querySelector("main")!;
        return {
          find: box("[data-testid=new-find]"),
          win: box(".plate-win"),
          actions: box(".board-foot .actions"),
          foot: box(".board-foot"),
          findSize: parseFloat(style("[data-testid=new-find]").fontSize),
          findWeight: Number(style("[data-testid=new-find]").fontWeight),
          footSize: parseFloat(style(".board-foot").fontSize),
          titleSize: document.querySelector(".big-win") ? parseFloat(style(".big-win").fontSize) : 0,
          overflow: foot.scrollHeight - foot.clientHeight,
          mainScroll: main.scrollHeight - main.clientHeight,
          pageScroll: document.documentElement.scrollHeight - innerHeight,
        };
      });
      // Two finds on a phone on its side take two lines in the room the buttons leave, so they are set one step smaller there.
      const squeezed = viewport.height < 400 && line.startsWith("New finds");
      expect(plate.findWeight).toBeGreaterThanOrEqual(700);
      expect(plate.findSize).toBeGreaterThanOrEqual(squeezed ? 12 : plate.footSize);
      if (bigWin && !squeezed) expect(plate.findSize).toBeGreaterThanOrEqual(plate.titleSize);
      expect(plate.overflow, "the plate has no content that runs past it").toBeLessThanOrEqual(1);
      for (const [name, box] of [["the line", plate.find], ["the number", plate.win], ["the buttons", plate.actions]] as const) {
        expect(box.left, `${name} is inside the plate on the left`).toBeGreaterThanOrEqual(plate.foot.left);
        expect(box.right, `${name} is inside the plate on the right`).toBeLessThanOrEqual(plate.foot.right + 1);
        expect(box.top, `${name} is inside the plate at the top`).toBeGreaterThanOrEqual(plate.foot.top - 1);
        expect(box.bottom, `${name} is inside the plate at the bottom`).toBeLessThanOrEqual(plate.foot.bottom + 1);
      }
      expect(plate.find.bottom, "the line is above the number or beside it, never over it").toBeLessThanOrEqual(plate.win.bottom);
      expect(plate.mainScroll).toBeLessThanOrEqual(0);
      expect(plate.pageScroll).toBeLessThanOrEqual(0);
    });
  }
}

test("on a phone on its side the line takes the place of the title, which a screen reader still has", async ({ page }) => {
  await page.setViewportSize({ width: 844, height: 390 });
  await page.emulateMedia({ reducedMotion: "reduce" });
  await open(page, "/?seed=154");
  await playRound(page);
  await atRest(page);

  await expect(newFind(page)).toBeVisible();
  const title = await page.locator(".big-win").boundingBox();
  expect(title!.width).toBeLessThanOrEqual(1);
  await expect(page.locator(".big-win")).toHaveText("Big win");
});
