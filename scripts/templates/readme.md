[![Last Breath, a hold-and-spin game solved exactly. A board of crates and a Minor jackpot coin with a Big win of 21.65 credits.](docs/images/social-preview.png)](https://walidelkersh.github.io/last-breath/)

[Play it in the browser](https://walidelkersh.github.io/last-breath/)

Last Breath is a hold-and-spin game with no base game. Each bet buys one dive, which is a full round on an empty 5x3 board, and the coins that land stay in their cell while a clock of breaths decides when the round ends. I have built four dives, Classic, Drift, Tank and Free, with the engines, an exact solver and a simulator written in C#. Free is the dive with a choice: on the last breath the player may throw away the cheapest crate for one more breath. The client is a Blazor WebAssembly app that runs the same engine in the browser, and it is a demo with play money. It plays all four dives.

The client keeps a run in the browser. A run starts at 1,000.00 and ends when the balance reaches 2,000.00 or falls under the smallest bet, and the round that reaches the goal has a short moment of surfacing before the debrief. In the maths view the selection also gives the chance of reaching the goal from the balance if the chosen bet is kept on the chosen dive, read from a report the lab writes. The log keeps the runs and the finds, which are the three jackpot coins and the Grand on each dive, and a find that has not landed shows the chance that one dive lands it, worked out from the solver's final crate probabilities. Today's dive is one round of Free a day on a seed made from the date, so every player meets the same sea. It stakes nothing, and each call is scored against best play from the solver's table.

Every dive returns about 96% of the bet. The exact figures come from the solver, and a Python script recomputes them in fractions and agrees to 1e-12. Classic returns {{classic.rtp}} with a standard deviation of {{classic.sd}} bets per round, a hit frequency of {{classic.hit}} and {{classic.spins}} spins on average, and its Grand lands about once in {{classic.grand_odds}} rounds. Drift returns {{drift.rtp}} with a standard deviation of {{drift.sd}}, a hit frequency of {{drift.hit}}, {{drift.spins}} spins and a Grand once in {{drift.grand_odds}} rounds. Tank returns {{tank.rtp}} with a standard deviation of {{tank.sd}}, a hit frequency of {{tank.hit}}, {{tank.spins}} spins and a Grand once in {{tank.grand_odds}} rounds. Free returns {{free.rtp}} with best play and {{free.rtp_naive}} for a player who never jettisons, with a standard deviation of {{free.sd}}, a hit frequency of {{free.hit}} and {{free.spins}} spins under best play.

I also played {{rounds}} rounds of each dive with seed {{seed}} through the real engines, and the simulated returns were {{classic.sim_rtp}}, {{drift.sim_rtp}} and {{tank.sim_rtp}}, and {{free.sim_rtp}} for Free with best play. That is one seed per dive, and the Grand carries most of the variance in Classic and Tank, so a single seed can land a standard error or so from the exact figure, as it did for those two. The engines, the solvers and the Python check all follow one reading of the rules, so none of them can show that I misread a rule. Wreck and Crew are not built. The browser tests pass in Chromium, Firefox and WebKit, but I have not tried the client on a real iPhone, a real Mac or with a screen reader.

## Build, test and run

The build needs the .NET 8 SDK or newer. The browser tests need Node 18 or newer, and they publish the client, serve it and drive Chromium. Setting `E2E_BROWSERS=all` runs them in Firefox and WebKit as well.

```
dotnet build LastBreath.sln -c Release
dotnet test LastBreath.sln -c Release
dotnet run --project src/LastBreath.Web
cd tests/e2e && npm install && npx playwright install chromium && npx playwright test
```

The lab is the console project. Its `play` command plays one round from a seed, `solve` solves each dive exactly, `goal` works out the chance of reaching the goal with each bet kept, `simulate` plays rounds through the real engines, `export-pool` and `tune` write a ticket pool and search for the crate numerator, and `policy-gap` writes the study of Free Dive's choice. The Python check is a separate script, run as `python -I scripts/independent_check.py`, that reads the same config.

```
dotnet run --project src/LastBreath.Lab -c Release -- play --dive tank --seed 54
dotnet run --project src/LastBreath.Lab -c Release -- simulate --dive classic,static,tank --rounds 10000000 --seed 1
```

Running `bash scripts/reproduce.sh` repeats the solve, the Python check and the simulation, and then rewrites the documents.

## Documents

The [game design](docs/game-design.md) describes the game and the dives. The [math](docs/math.md) gives the formulas, the exact figures and how I checked them, the [PAR sheet](docs/par-sheet.md) has the tables for each dive, and [Free Dive](docs/free-dive.md) studies its jettison: what each answer is worth and where best play draws the line. Scripts write all four from the reports and the solver, so edit the templates in `scripts/templates` and not the documents.

## License

MIT, see `LICENSE`.
