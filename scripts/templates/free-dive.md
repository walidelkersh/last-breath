# Free Dive and the jettison

Free Dive is the one dive with a real choice inside the round. This document shows what each answer to that choice is worth, how much best play gains over the simple habits, and where the line between keeping and jettisoning falls. The lab command `lab policy-gap` writes every number in it from the exact solver, for config version {{version}}. Money is in bets.

## The rule

Free Dive runs the Classic clock on its own coin table. The clock starts at {{clock}} breaths, a spin that lands anything sets it back to {{refill}}, and a spin that lands nothing costs one breath. Each empty cell lands a crate with probability {{numerator}} in 1,000,000. The coins come from the heavy table, which has no crate below {{floor}}, and that floor is what makes the choice close.

When the clock is down to its last breath and the board holds a cash crate, the player is offered a jettison before the next spin. A jettison throws away the cheapest cash crate on the board, the one with the lowest cell index on a tie, and sets the clock to {{jettison_refill}}, so it buys one extra breath. A round allows {{limit}} jettisons, and they can come back to back. Jackpot coins are never thrown away, so a board that holds only jackpot coins gets no offer. A crate that goes never pays, and its cell can land again on the very next spin.

## Four ways to answer

I solve four policies exactly. Best play takes the answer with the higher expected award and keeps on an exact tie. The heuristic throws away a crate worth {{floor}} or less, which on this table means the cheapest crate whenever one is on the board. Naive play never jettisons, and the last policy always does.

{{policies}}

Best play returns {{rtp.optimal}}, the figure the crate chance is tuned to. Never jettisoning returns {{rtp.naive}}, which is {{gap}} percentage points less, and the heuristic gives up {{gap_heuristic}} points. Always jettisoning returns {{rtp.always}}, because it throws away crates worth far more than the breath they buy.

Best play and the heuristic hit equally often. They answer alike on a board of {{up_to}} crates or fewer, and from {{keep_from}} crates on, {{limit}} jettisons cannot empty the board, so the chance of ending with nothing is the same. Best play meets {{offers}} offers a round on average and takes {{jettisons}} of them. It declines {{declined}} of the offers it meets, counted by how often each offer comes up. I aimed for a share between 20% and 40%, so that the choice is a real one and not a button that is always right to press.

## When to jettison

At an offer the rest of the round depends only on the number of crates on the board, the jettisons left, and the values of the cheapest cash crates, as many of them as there are jettisons left. At most that many more crates can go, each one is the cheapest at the time, and every other crate only adds to the award. There are {{states}} such states. For each I compare Keep, the expected award still to come if the player keeps and plays well afterwards, with Jettison, which is minus the crate plus the expected award after it.

Best play follows a simple rule. It throws away a {{floor}} crate on a board of 1 to {{up_to}} crates, keeps it from {{keep_from}} crates on, and never throws away a crate worth {{next}} or more. The rule is the same with one jettison left and with two. On a small board many cells are empty, so one more spin has a good chance to land something and refill the clock, and that breath is worth more than a quarter of the bet. On a larger board fewer cells are empty, a breath buys less, and the crate is worth more than the breath. Near a full board the Grand is close, and a jettison reopens a cell that must land again before the board can fill, so keeping wins by a wide margin.

The tables give the better answer and the margin it wins by, in bets, for each number of crates and each value of the cheapest crate. With two jettisons left the margin also depends on the second cheapest crate, so where it varies the table gives its range.

**Two jettisons left.**

{{map.2}}

**One jettison left.**

{{map.1}}

## How often each offer comes

These are the chances that a round under best play meets each offer, with two jettisons left pooled over the second cheapest crate. A chance below 0.01% prints as such. The value of every one of the {{states}} states, with its chance under best play and under naive play, is in `reports/solve-free.json`.

**Two jettisons left.**

{{occupancy.2}}

**One jettison left.**

{{occupancy.1}}

## Where the gap to naive play comes from

A naive player meets offer $s$ with chance $d(s)$ and keeps. Best play would have gained $\max(0, J(s) - K(s))$ there, where $J$ and $K$ are the values of jettisoning and keeping with best play afterwards. By the performance difference lemma, the gap between the two policies is exactly these gains weighted by $d(s)$:

```math
\mathrm{RTP}_{\text{best}} - \mathrm{RTP}_{\text{naive}} = \sum_{s} d(s)\,\max\bigl(0,\ J(s) - K(s)\bigr).
```

The sum comes to {{gap}} percentage points, which is the difference of the two RTPs, and a test checks that the two agree within $10^{-14}$. The ten offers below carry {{top_share}} of it. A naive player never jettisons, so each of them has two jettisons left.

{{gap_table}}

## Worked examples

{{examples}}

The first two rows are the same position with a different crate. Throwing away a quarter of the bet to restart an empty board with two breaths is worth it, and throwing away half of the bet is not. The last row can be checked by hand. Keeping with 14 crates on the last breath is one spin of the last empty cell. It lands with chance {{hand.p}}, and then the board is full and pays the crate, {{hand.mu}} on average, and the Grand of 1,000. So Keep is {{hand.p}} × {{hand.sum}} = {{hand.keep}}.

## How I checked these figures

- The solver's state keeps only the cheapest crates. A test solves the same game over the full composition of the board, the count of every tier, which is 490,314 boards with nothing compressed. The RTP and $E[A^2]$ of all four policies agree within $10^{-12}$.
- `scripts/independent_check.py` works the dive out again in exact fractions, by other methods. It pushes each policy forward from the empty board, takes the cheapest crates after a spin from order statistics of the crates that land, and finds best play from a separate top-down recursion. It matches `reports/solve-free.json` within $10^{-12}$ on every figure of every policy, and on the values, the chances and the answer at all {{states}} offers.
- A test plays 200,000 rounds of the engine under best play and under the heuristic, and checks the mean award, the hit frequency and the final crate count against the solve.
- `lab simulate` plays 10 million rounds under each policy, and `lab export-pool` writes a pool of validated tickets for best play, the heuristic and naive play. [math.md](math.md) gives the results.

## What this does not show

- The client plays Free Dive, and in the maths view it can show Keep and Jettison from this table at each offer. It reads the values from `reports/solve-free.json` and does not solve the dive itself.
- Best play assumes the player knows the exact value of each answer. The heuristic is the simple rule a player might use instead, and it returns {{rtp.heuristic}}.
- The engine, the solver and the Python check all follow one reading of the rules, which is mine.
