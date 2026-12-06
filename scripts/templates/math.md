# The math of Last Breath

This document sets out the rules of the four dives I have built as maths, the exact figures that follow from them, and how I checked those figures. The script `scripts/generate_docs.py` writes every number in it from `config/dives.json` and from `reports/`, for config version {{version}}. Money is in bets unless I say otherwise. [par-sheet.md](par-sheet.md) has the full tables, and [game-design.md](game-design.md) has the rules in plain words.

## What the dives share

A round starts on an empty board of {{cells}} cells. On every spin each empty cell draws once, and the draws are independent. A cell lands a crate with the dive's probability $p$ and otherwise stays empty. A crate stays in its cell for the rest of the round, so cells only fill up. The round ends when the board is full or the clock runs out. A full board pays the Grand of {{grand}} bets on top of the coins on the board. Tank has one more outcome, the air tank, and Free adds a choice, the jettison. I describe both in their own sections.

A crate holds a coin. The coin is drawn from the dive's weight table, and that draw is independent of whether, where and when the crate landed. The clock only asks whether something landed and never what it was worth. These two facts make the number $N$ of crates on the final board independent of the coin values, so the award is

```math
A = \sum_{i=1}^{N} V_i + G\,\mathbf{1}[N = 15],
```

where the $V_i$ are independent coin values with mean $\mu$ and variance $\sigma^2$, and $G$ is the Grand. In Classic, Drift and Tank everything below follows from the law of $N$. Free is the exception, and its section explains why. Given $N = m$ the coins add to a sum with mean $m\mu$ and variance $m\sigma^2$, and a full board adds $G$ to it. Taking expectations gives the RTP and the second moment:

```math
\begin{aligned}
\mathrm{RTP} = E[A] &= \mu\,E[N] + G\,P(N = 15),\\
E[A^2] &= \sigma^2 E[N] + \mu^2 E[N^2] + 2G\mu \cdot 15\,P(N = 15) + G^2 P(N = 15),\\
\mathrm{SD}(A) &= \sqrt{E[A^2] - E[A]^2}.
\end{aligned}
```

A round pays something exactly when at least one crate lands, because the smallest coin is worth {{smallest_coin}}. So the hit frequency is $1 - P(N = 0)$, and the chance of the Grand is $P(N = 15)$. The largest award that can happen is $15\,V_{\max} + G$, where $V_{\max}$ is the largest coin with a weight above zero. The cap of {{cap}} bets is higher than every reachable maximum, so it never binds and the formulas need no cap term. The engine still applies it, so a wrong config could not overpay.

The solver finds the law of $N$ and the expected number of spins exactly, by backward induction over states, and the formulas above give the rest. It also builds the whole award distribution by convolving the coin law $N$ times. The simulator uses that distribution for its chi-square test on the award.

A state only has to remember what the future depends on. Every empty cell draws from the same table, so it does not matter which cells are empty, only how many. That is why a state counts crates and never positions.

### The coin tables

Weights are out of 100,000. Classic draws from the mixed table, Drift from the shallow table, Tank from the light table and Free from the heavy table. The shallow table has no Major, and the heavy table has no crate below {{free.floor}}.

{{coins}}

The coin mean $\mu$ is {{classic.mu}} for the mixed table, {{drift.mu}} for the shallow table, {{tank.mu}} for the light table and {{free.mu}} for the heavy table. The variances $\sigma^2$ are {{classic.var}}, {{drift.var}}, {{tank.var}} and {{free.var}}.

## Classic

The clock starts at {{classic.clock}} breaths. A spin that lands at least one crate sets the clock back to {{classic.refill}}, and a spin that lands nothing lowers it by one. The round ends on a full board or when the clock reaches 0. Each empty cell lands a crate with probability $p$, which is {{classic.numerator}} in 1,000,000, or {{classic.p}}.

**State space.** A state is $(n, o)$, with $n$ crates on the board and $o$ breaths left. With $e = 15 - n$ empty cells, the number $K$ of crates that land on the next spin is binomial, with probability mass $b_e(k) = \binom{e}{k} p^k (1-p)^{e-k}$. Let $F_{n,o}(m)$ be the probability that the round ends with $m$ crates when it starts from $(n, o)$. After a spin the clock is $o'$, and the round has ended if the board is full or $o' = 0$:

```math
o' = \begin{cases} o - 1 & K = 0,\\ {{classic.refill}} & K \ge 1, \end{cases}
\qquad
F_{n,o}(m) = \sum_{k=0}^{e} b_e(k)\,\Phi_k(m),
\qquad
\Phi_k(m) = \begin{cases}
\mathbf{1}[m = n + k] & n + k = 15 \text{ or } o' = 0,\\
F_{n+k,\,o'}(m) & \text{otherwise.}
\end{cases}
```

The expected number of spins $S_{n,o}$ follows the same recursion, with $S_{n,o} = 1 + \sum_k b_e(k)\,S_{\text{next}}$ and $S = 0$ once the round has ended. The state $(n, o)$ needs only states with more crates or with the same crates and fewer breaths. I fill the table with $n$ from 14 down to 0 and $o$ from 1 up to {{classic.refill}}, which is one pass over {{classic.states}} states, and read the answer from $F_{0,{{classic.clock}}}$.

**A check by hand.** A round ends with no crates only if all {{classic.clock}} of its spins land nothing, and a spin lands nothing only if all {{cells}} empty cells miss. So

```math
P(N = 0) = \left((1-p)^{15}\right)^{3} = (1-p)^{45}.
```

With $p$ = {{classic.p}} that is {{classic.nothing}}, the first entry of the distribution below. The script that writes this document stops if the formula and the report differ by more than $10^{-12}$.

**Exact figures.**

{{figures.classic}}

**Final crate distribution.**

{{distribution.classic}}

The Grand is rare, and it carries {{classic.grand_share_rtp}} of the RTP but {{classic.grand_share_e2}} of $E[A^2]$.

**Checks.** The simulated figures come from {{classic.rounds}} rounds of the real engine with seed {{classic.seed}}.

{{checks.classic}}

The mean award is {{classic.sim_dist}} standard errors from the exact RTP, and its 99% interval is {{classic.sim_low}} to {{classic.sim_high}}. The chi-square of the final crate count is {{classic.chi_crates}} on {{classic.chi_crates_df}} degrees of freedom, against a limit of {{classic.chi_crates_limit}} at the 0.001 level. The chi-square of the award in {{classic.buckets}} buckets is {{classic.chi_award}} on {{classic.chi_award_df}} degrees of freedom, against {{classic.chi_award_limit}}. The first {{classic.tickets_checked}} rounds were turned into tickets and validated, and {{classic.tickets_invalid}} failed. The pool export of {{classic.pool_tickets}} tickets with seed {{classic.pool_seed}} had {{classic.pool_valid}} valid, and its mean win was {{classic.pool_mean}} against the exact {{classic.pool_exact}}, inside the 99% interval {{classic.pool_low}} to {{classic.pool_high}}.

## Drift

Drift plays exactly {{drift.clock}} spins, and a landing never changes that. Each empty cell lands a crate with probability $p$, which is {{drift.numerator}} in 1,000,000, or {{drift.p}}. Suppose for a moment that the round always plays all {{drift.clock}} spins. Each cell then behaves on its own, and it is still empty at the end only if it missed every time. So $N$ is binomial and there is a closed form:

```math
q = 1 - (1-p)^{6}, \qquad N \sim \mathrm{Binomial}(15, q), \qquad P(N = m) = \binom{15}{m} q^m (1-q)^{15-m}.
```

The mean number of crates is $15q$. The real round stops early on a full board. That shortens the round but cannot change $N$, because no cell is left to fill. Spin $t + 1$ is played exactly when the board is not full after $t$ spins, so

```math
E[\text{spins}] = \sum_{t=0}^{5} \left(1 - \left(1 - (1-p)^{t}\right)^{15}\right).
```

Only a full board stops Drift early, so the mean number of spins is {{drift.clock}} minus {{drift.spins_short}}. The solver also runs a backward induction over $(n, s)$, where $s$ is the spins left, which is {{drift.states}} states. A test checks the closed form against it. The script that writes this document recomputes $15q$ and all 16 values of $P(N = m)$ and stops if any differs from the report by more than $10^{-12}$.

**Exact figures.**

{{figures.drift}}

**Final crate distribution.**

{{distribution.drift}}

The Grand carries {{drift.grand_share_rtp}} of the RTP and {{drift.grand_share_e2}} of $E[A^2]$, which is much less than in the other two dives.

**Checks.** The simulated figures come from {{drift.rounds}} rounds of the real engine with seed {{drift.seed}}.

{{checks.drift}}

The mean number of spins differs from {{drift.clock}} by only {{drift.spins_short}}, so the standard error of that row is tiny and its difference in standard errors says little. The mean award is {{drift.sim_dist}} standard errors from the exact RTP, and its 99% interval is {{drift.sim_low}} to {{drift.sim_high}}. The chi-square of the final crate count is {{drift.chi_crates}} on {{drift.chi_crates_df}} degrees of freedom, against a limit of {{drift.chi_crates_limit}} at the 0.001 level. The chi-square of the award in {{drift.buckets}} buckets is {{drift.chi_award}} on {{drift.chi_award_df}} degrees of freedom, against {{drift.chi_award_limit}}. The first {{drift.tickets_checked}} rounds were turned into tickets and validated, and {{drift.tickets_invalid}} failed. The pool export of {{drift.pool_tickets}} tickets with seed {{drift.pool_seed}} had {{drift.pool_valid}} valid, and its mean win was {{drift.pool_mean}} against the exact {{drift.pool_exact}}, inside the 99% interval {{drift.pool_low}} to {{drift.pool_high}}.

## Tank

The clock starts at {{tank.clock}} breaths and nothing refills it, so every spin costs one breath. An empty cell now has four outcomes: a crate with probability $p$, an air tank worth $+j$ breaths with probability $t_j$ for $j = 1, 2, 3$, or nothing. The numerators are in the table below. A tank counts only while fewer than {{tank.tank_limit}} have counted in the round. A tank drawn after that counts as nothing. Counted tanks add their breaths and clear in the same spin, so a tank never fills a cell, and a full board always means 15 crates.

{{landing.tank}}

**State space.** A state is $(n, o, k)$: crates on the board, breaths left and tanks counted so far. A spin from $(n, o, k)$ lands $c$ crates, counts $r$ tanks and adds $a$ breaths. The next state is $(n + c,\ o - 1 + a,\ k + r)$, and the round has ended if $n + c = 15$ or $o - 1 + a = 0$. Tank types do not depend on the cell, so the first $r$ counted tanks are $r$ independent draws, and the law of $(c, r, a)$ does not depend on the order of the cells. The solver builds it by folding the empty cells one at a time over $(c, k, a)$, and the recursion has the same shape as Classic:

```math
F_{n,o,k}(m) = \sum_{c,\,r,\,a} \Pr(c, r, a \mid e, k)\,\Phi(m),
\qquad
\Phi(m) = \begin{cases}
\mathbf{1}[m = n + c] & n + c = 15 \text{ or } o - 1 + a = 0,\\
F_{n+c,\;o-1+a,\;k+r}(m) & \text{otherwise.}
\end{cases}
```

**Why a pass is enough.** Every move either raises $n$ because a crate landed, raises $k$ because a tank counted, or lowers $o$ because nothing happened. Without the limit this would fail. A spin that lands one +1 tank and no crate maps $(n, o)$ to itself, and $o$ would have no upper bound, so the solve would need a linear system on an infinite state space. With the limit there are no cycles. I fill the table with $k$ from {{tank.tank_limit}} down to 0, then $n$ from 14 down to 0, then $o$ from 1 up. With $k$ tanks counted the clock is at most the starting clock plus three breaths per tank, so it never passes {{tank.breath_ceiling}}. The solver visits {{tank.states}} states. A test checks that Tank with no tanks and Classic's refill solves to Classic's answer within $10^{-15}$.

**Exact figures.**

{{figures.tank}}

**Final crate distribution.**

{{distribution.tank}}

The Grand carries {{tank.grand_share_rtp}} of the RTP and {{tank.grand_share_e2}} of $E[A^2]$.

**Checks.** The simulated figures come from {{tank.rounds}} rounds of the real engine with seed {{tank.seed}}.

{{checks.tank}}

The mean award is {{tank.sim_dist}} standard errors from the exact RTP, and its 99% interval is {{tank.sim_low}} to {{tank.sim_high}}. The chi-square of the final crate count is {{tank.chi_crates}} on {{tank.chi_crates_df}} degrees of freedom, against a limit of {{tank.chi_crates_limit}} at the 0.001 level. The chi-square of the award in {{tank.buckets}} buckets is {{tank.chi_award}} on {{tank.chi_award_df}} degrees of freedom, against {{tank.chi_award_limit}}. The first {{tank.tickets_checked}} rounds were turned into tickets and validated, and {{tank.tickets_invalid}} failed. The pool export of {{tank.pool_tickets}} tickets with seed {{tank.pool_seed}} had {{tank.pool_valid}} valid, and its mean win was {{tank.pool_mean}} against the exact {{tank.pool_exact}}, inside the 99% interval {{tank.pool_low}} to {{tank.pool_high}}.

## Free

Free uses the Classic clock: {{free.clock}} breaths, back to {{free.refill}} whenever a crate lands. Each empty cell lands a crate with probability $p$, which is {{free.numerator}} in 1,000,000, or {{free.p}}, and the coins come from the heavy table. Free adds one choice. Before a spin on the last breath, if jettisons are left and the board holds a cash crate, the player may throw away the cheapest cash crate. The clock then goes to {{free.jettison_refill}} instead of staying at 1, so the jettison buys one more breath, and a round allows {{free.limit}} of them. Jackpot coins are never thrown away. [free-dive.md](free-dive.md) studies the choice in full: the value of each answer at every offer, the rule best play follows and where its gain comes from.

**Why the law of $N$ is not enough.** A jettison always takes the cheapest crate, so the crates left at the end are not a random sample of the coin law. The award no longer follows from the final crate count, and I solve $E[A]$ and $E[A^2]$ directly. A round still pays something exactly when its final board holds a crate, so the hit frequency is still $1 - P(N = 0)$.

**State space.** A state is $(n, o, j, L)$: crates on the board, breaths left, jettisons left, and $L$, the tiers of the $\min(j, c)$ cheapest cash crates, where $c$ counts the cash crates. At most $j$ more crates can go, and each one is the cheapest at its time, so $L$ decides every future jettison. Every other crate only adds its value to the award, so the award still to come does not depend on it. That gives {{free.states}} states. A test solves the same game over the full composition of the board, the count of every tier, which is 490,314 boards, and the two agree within $10^{-12}$ under every policy.

**Recursion.** Let $F(s)$ be the expected award still to come from state $s$, counted from the board as it stands, and $M(s)$ its second moment. The solver folds the $e = 15 - n$ empty cells of a spin one at a time over the crates landed and the new $L$. For each outcome it carries the chance $P$ and the chance-weighted sum $S_1$ and square $S_2$ of the value that landed. An outcome that leads to state $s'$ adds

```math
F(s) \mathrel{+}= S_1 + P\,F(s'), \qquad M(s) \mathrel{+}= S_2 + 2 S_1 F(s') + P\,M(s'),
```

with $F(s') = G$ and $M(s') = G^2$ when the board fills, and $0$ when the clock runs out. At an offer the player compares keeping with jettisoning the cheapest crate, worth $v$:

```math
K = F_{\text{spin}}(n, 1, j, L), \qquad J = -v + F(n - 1,\ {{free.jettison_refill}},\ j - 1,\ L \text{ without its first entry}),
```

and the second moment of a jettison is $v^2 - 2v\,F' + M'$, where $F'$ and $M'$ belong to the state after it. Every move raises $n$, lowers $o$ or lowers $j$, so one pass with $j$ ascending, $n$ descending and $o$ ascending solves a policy. Best play takes the larger of $K$ and $J$ and keeps on a tie. The other three policies fix the answer in advance: the heuristic jettisons a crate worth {{free.floor}} or less, naive play never jettisons and the last policy always does. A second pass forward from the empty board gives the chance that a round meets each offer.

**A check by hand.** With 14 crates on the last breath, keeping is one spin of the last empty cell, which fills the board with chance $p$, so $K = p(\mu + G)$. The script that writes this document stops if any such offer in the report differs from that by more than $10^{-12}$.

**Exact figures, best play.** The crate chance is the integer numerator that puts best play closest to 96%.

{{figures.free}}

**The four policies.**

{{policies.free}}

Never jettisoning returns {{free.rtp_naive}}, so the choice is worth {{free.naive_gap}} percentage points to a player who makes it well. Best play declines {{free.declined}} of the offers it meets, counted by how often each comes up.

**Final crate distribution, best play.**

{{distribution.free}}

**Checks.** The Python check below agrees with the report on every figure of every policy and on all {{free.offers_states}} offers. The simulated figures come from {{free.rounds}} rounds of the real engine under each policy, with seed {{free.seed}}. Free has no exact award law to cut award buckets from, so each policy also plays a second run of the same length with seed {{free.reference_seed}}. The 12 buckets are cut from that second run, and a two-sample chi-square compares the two runs, dividing each squared difference by the sum of the two counts. Every other check is against the exact figures, and that includes the jettisons a round. The middle columns give each simulated figure's distance from the exact one in standard errors.

{{checks.free}}

The first {{free.tickets_checked}} rounds of each main run were turned into tickets and validated, and {{free.tickets_invalid}} failed. The pool export of {{free.pool_tickets}} tickets with seed {{free.pool_seed}} ran once for each policy a pool can be played with, and every ticket validated:

{{pools.free}}

## Reaching the goal

A run starts at {{goal.from}} and aims for {{goal.to}}. In the maths view the selection gives the chance of getting there from the balance if the chosen bet is kept on the chosen dive until the run ends, and each bet chip gives the same chance for its own bet. This section explains how I compute it.

**The setup.** Keep one bet $b$ on one dive. A round takes $b$ from the balance and pays $Ab$, where $A$ is the award in bets. The run ends when the balance reaches {{goal.to}}, or when it falls under $b$ and the bet can no longer be paid. Every coin is a whole number of twentieths of a bet, so every award is too, and I count the balance in units of $b/20$. A round costs 20 units. If $p_k$ is the chance that a round pays $k$ units and $g$ is the goal in units, the chance $h(x)$ of reaching the goal from $x$ units satisfies

```math
h(x) = \sum_{k \ge 0} p_k\, h(x - 20 + k) \quad \text{for } 20 \le x < g, \qquad h(x) = 1 \text{ for } x \ge g, \qquad h(x) = 0 \text{ for } x < 20.
```

The law $p_k$ is the award distribution the solver already builds. Free has none, because the calls change the award, so Free has no chance here. In matrix form the equation is $(I - K)h = t$ over the states $20 \le x < g$, with $K_{xy} = p_{y - x + 20}$ and $t_x$ the chance that one round from $x$ reaches the goal. At the smallest bet that is {{goal.states}} states. A balance between two points of the lattice has the chance of the point under it, because the goal and the bet are both on the lattice. A run from a higher balance can play the same rounds and stay ahead, so $h$ never falls as the balance rises.

Plain iteration converges slowly here, because a run at a small bet lasts a long time: the longest mean run from any balance is {{goal.longest}} rounds. I first solved Classic at 10.00 with Gauss-Seidel, and the small bets needed a better method.

**The method.** The matrix $I - K$ is Toeplitz, since an entry depends only on $y - x$. It has 20 diagonals under the main one, because a round loses at most 20 units, and it is dense above it, because the Grand pays {{grand}} bets. Its symbol factors as

```math
a(z) = 1 - \sum_{k} p_k z^{k-20} = a_+(z)\,a_-(z), \qquad a_-(z) = 1 - \sum_{j=1}^{20} \gamma_j z^{-j},
```

where $\gamma_j$ is the chance that a walk started at 0 first goes below 0 by landing on $-j$. This is the Wiener-Hopf factorization. I find $\gamma$ by a fixed-point sweep that starts from zero and rises to the answer, which takes at most {{goal.sweeps}} sweeps, and then $a_+$, which has only powers $z^0$ and up, by dividing $a$ by $a_-$ from the top. The remainder of that division is at most {{goal.factor_error}}. On the half-line the Toeplitz matrix of $a$ is then exactly $T(a_+)\,T(a_-)$, an upper triangular Toeplitz matrix times a lower triangular one with 20 diagonals. Cutting both at the goal drops the rows of the lower factor that reach past it, at most 20, so the finite matrix differs from $T_n(a_+)\,T_n(a_-)$ by a matrix of rank 20. The Woodbury identity handles that with one more system of 20 by 20. A system with $T_n(a_-)$ is a forward substitution with 20 terms a row. A system with $T_n(a_+)$ is a product with the power series of $1/a_+$, which Newton's method finds. Every product with a Toeplitz matrix is an FFT convolution, and a few steps of iterative refinement against the residual finish the solve. All {{goal.tables}} systems, every bet on Classic, Drift and Tank, take seconds.

**Accuracy.** I check every solution by summing $(I - K)h - t$ directly, without the FFT. The largest residual of the {{goal.tables}} systems is {{goal.residual}}. The error in $h$ is at most the residual times the largest row sum of $(I - K)^{-1}$, and that row sum is the longest mean run from any balance. The solver finds it by solving the same system with 1 on the right, and it is {{goal.longest}} rounds, so every chance is right to within {{goal.bound}}.

**Checks.** The tests in `tests/LastBreath.Tests/GoalSolverTests.cs` solve a fair coin walk, where $h(x) = x/g$ as in the gambler's ruin, two biased coins against their closed form, and small random walks against Gaussian elimination. Classic at 10.00 gives {{goal.classic.b1000_long}}, which matches my Gauss-Seidel solve. Runs drawn from the award law of Classic and Tank to smaller goals agree with the solver within 4 standard errors. For every dive and every bet the residual is under $10^{-12}$ and the chance never falls as the balance rises.

**From {{goal.from}}.** The chance of reaching {{goal.to}} with each bet kept from the start of a run:

{{goal.table}}

**Why a larger bet is not always better.** Classic returns {{classic.rtp}} of the bet, a little less than the stake, so the longer a run lasts the more surely it loses. A larger bet makes the run shorter, and the chance rises with the bet from 0.20 to 2.00. Then it falls at 4.00 and rises again at 10.00, and the jackpots explain why. The Grand pays {{grand}} bets, so from a bet of {{goal.grand_reach}} up one Grand reaches {{goal.to}} from any balance that can pay the bet. A run then ends at its first Grand if not before, so the chance that it sees a Grand is the mean number of Grands in it, and by Wald's identity that is the mean number of rounds times the chance of a Grand in a round. At 4.00 a run is about half as long as at 2.00, so it sees about half as many Grands, and a Major of {{goal.major}} bets cannot make up the rest. At 10.00 a Major pays {{goal.major_top}}, and from {{goal.from}} one Major nearly reaches the goal on its own. For Classic:

{{goal.classic_table}}

At {{goal.grand_reach}} the Grands in a run come to {{goal.classic.b200_grands}}, against a chance of {{goal.classic.b200}}, so the Grand is nearly all of it. Tank has the same shape. Its Major comes once in {{goal.tank.major_odds}} rounds, against once in {{goal.classic.major_odds}} on Classic, so it gains less at 10.00. Drift has no Major, and its chance is about the same at 4.00 and 10.00.

**Changing the bet.** These chances are for one bet kept until the run ends. A player may change the bet between rounds, and that can do better. Choosing before each round the bet with the best chance from the balance does at least as well as keeping any one of them, and a run at 10.00 that falls under 10.00 has ended where a smaller bet could play on. The best plan is a choice of bet at every balance, and I have not computed it.

**What the page reads.** The page never solves this. `lab goal` writes `reports/goal.json` with the config hash, and the page carries that file. For each of the {{goal.tables}} pairs of dive and bet it holds the chance at a balance of one bet, rounded to a tenth of a percent, and then the steps, in units of $b/20$, from there to the balance where the rounded chance first reaches each next tenth. Since $h$ never falls, those steps are enough. The page adds them up once and finds the balance among them with a binary search, so it shows the exact chance rounded to a tenth with nothing in between to interpolate. The {{goal.tables}} tables hold {{goal.steps}} steps, and the file is {{goal.kb}} KB. A test compares what the page shows with a fresh solve at every cent from one bet to {{goal.to}}, for every dive and bet.

## How I checked the figures

I used four checks, and each one catches a different kind of mistake.

The exact solver is C# in `src/LastBreath.Core/Analysis`, and `lab solve --all` writes its results to `reports/solve-<dive>.json`. Its tests include hand-worked cases, the Drift closed form against its induction, Tank against Classic as described above, Free against the full composition of the board, and each solver against 200,000 rounds of its own engine.

`scripts/independent_check.py` recomputes the same figures in Python with `fractions.Fraction`, using only the standard library and none of the C# code. It uses different methods. It pushes probability forward from the empty board until every round has ended, and it counts the crates and tanks that land on a spin with a multinomial over the empty cells, where the solver folds the cells one at a time. For Free it pushes each policy forward, takes the cheapest crates after a spin from order statistics of the crates that land, and finds best play from a separate top-down recursion. It compares the RTP, $E[A^2]$, the hit frequency, the mean spins, the Grand probability and all 16 crate probabilities with the reports, and for Free also the offers, the jettisons and the value, chance and answer at every offer. It fails on any difference above $10^{-12}$. The continuous integration run does this on every push to the main branch and on every pull request.

`lab simulate` plays the real engines from one PCG32 stream and compares the result with the exact solve. For Free it plays each policy in turn, checks the jettisons a round as well, and tests the award buckets against a second run, because Free has no exact award law. It requires the mean award, the hit frequency and the mean spins to be within 3 standard errors, and the two chi-squares to be under their limits. The mean award is tested twice, once with the textbook standard error and once with the standard error of 100 batch means. The first {{classic.tickets_checked}} rounds of each run are also converted to tickets and checked against the rules of their dive. The validator replays the board, the clock and the totals of every turn.

`lab export-pool` plays {{pool_tickets}} tickets from seed {{pool_seed}}, validates each one and refuses to write the pool unless all of them pass. A Free pool answers every offer by one policy, and each ticket names the policy and records every jettison. The pool is too large to track, so only the report next to it is in the repository.

To redo most of it, run `bash scripts/reproduce.sh`. It regenerates the solve reports and the goal report, runs the Python check, runs the simulation with seed {{seed}}, writes [free-dive.md](free-dive.md) with `lab policy-gap`, and rewrites these documents. It does not rerun the pool export, which takes `lab export-pool --dive classic,static,tank --tickets {{pool_tickets}}`, and for Free `lab export-pool --dive free --policy <policy> --tickets {{pool_tickets}}` once for each policy.

## What these checks do not show

- The {{rounds}}-round runs use one seed per dive, and the reports hold one run each. The result of a single seed is one draw from a distribution, not an estimate of its spread.
- The Grand carries most of the variance in Classic and Tank. The Grand term $G^2 P(N = 15)$ makes up {{classic.grand_share_e2}} of $E[A^2]$ in Classic and {{tank.grand_share_e2}} in Tank, against {{drift.grand_share_e2}} in Drift. A single seed's mean can therefore sit a standard error or so from the exact figure, and the Classic and Tank means do: {{classic.sim_dist}} and {{tank.sim_dist}} standard errors away. The Classic run saw {{classic.grands_seen}} Grands against {{classic.grands_expected}} expected, and the Tank run saw {{tank.grands_seen}} against {{tank.grands_expected}}. The simulated standard deviations are {{classic.sim_sd}} and {{tank.sim_sd}}, above the exact {{classic.sd_long}} and {{tank.sd_long}}, which fits the extra Grands.
- The engines, the solvers and the Python check all follow one reading of the rules, which is mine. If I read a rule wrongly, they would agree with each other and all be wrong. The checks show that the code does what I meant, and they cannot show that I meant the right thing.
- Free has no exact award law, so its award buckets are tested against a second run of the same engine. That test catches a run that strays, and it cannot catch a mistake the engine makes in both runs. The mean award, hit frequency, spins, jettisons and crate counts are still checked against the exact solve.
- The Python check does not recompute the chance of reaching the goal. Only the C# solver computes it, and its tests are the check.
- Wreck and Crew are not built, so this document covers four dives only.
