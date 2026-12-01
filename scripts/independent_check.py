"""Independent exact check of the Classic, Drift, Tank and Free dives.

It reads config/dives.json and works out, from the game rules alone and in exact fractions,
each dive's RTP, E[A^2], hit frequency, final crate count distribution, mean spins and Grand
probability. Probability mass is pushed forward one spin at a time from the empty board until
every round has ended, and the number of crates and tanks that land in a spin comes from a
multinomial count over the empty cells. A few results are then worked out a second way and
must agree exactly.

Free is worked out under four jettison policies: optimal, heuristic (jettison a crate worth at
most 0.25x), naive (never) and always. Its state adds the jettisons left and the lowest cash
values on the board, and the lowest values after a spin come from order statistics of the
crates that land. The optimal policy is the argmax of Keep and Jettison values from a separate
top-down recursion, and the forward pass under it must give the recursion's own RTP.

If reports/solve-<dive>.json exists, each of its values must match to 1e-12, or the script
exits non-zero.

    python -I scripts/independent_check.py --dives classic,static,tank,free
    python -I scripts/independent_check.py --self-test
"""
import argparse
import functools
import itertools
import json
import math
import sys
from fractions import Fraction
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CELLS = 15
TOLERANCE = Fraction(1, 10**12)
REPORT_KEYS = ["rtp", "e_a2", "hit_frequency", "mean_spins", "grand_probability"]
FREE_KEYS = ["rtp", "e_a2", "sd", "hit_frequency", "mean_spins", "grand_probability", "mean_crates",
             "offers", "jettisons", "declined_share"]
DECISION_KEYS = ["keep", "jettison", "occupancy", "occupancy_naive"]
HEURISTIC_UNITS = 250


def load_config():
    text = (ROOT / "config" / "dives.json").read_text(encoding="utf-8")
    return json.loads("\n".join(line for line in text.splitlines() if not line.lstrip().startswith("//")))


class Dive:
    def __init__(self, config, key):
        spec = config["dives"][key]
        self.key = key
        weights = config["weightTables"][spec["weightTable"]]
        jackpots = config["jackpots"]
        units = config["cashLadder"] + [jackpots["mini"], jackpots["minor"], jackpots["major"]]
        coins = [(Fraction(v, 1000), Fraction(w, 100_000)) for v, w in zip(units, weights)]
        self.units = units
        self.tier_probs = [w for _, w in coins]
        self.cash_tiers = len(config["cashLadder"])
        self.mu = sum(v * w for v, w in coins)
        self.coin_m2 = sum(v * v * w for v, w in coins)
        self.grand = Fraction(config["grand"], 1000)
        self.grand_units = config["grand"]
        self.limit = spec.get("jettisonLimit", 0)
        self.jettison_refill = spec.get("jettisonRefillTo")
        self.max_units = CELLS * max(v for v, w in zip(units, weights) if w > 0) + config["grand"]
        self.cap_units = config["cap"]
        self.clock = spec["startingClock"]
        self.refill = spec.get("refillTo")
        self.tank_limit = spec.get("tankLimit", 0)
        landing = {e["outcome"]: Fraction(e["numerator"], 1_000_000) for e in spec["landing"]}
        self.p_crate = landing.pop("Crate")
        self.tanks = {int(name.removeprefix("TankPlus")): p for name, p in landing.items()}
        self.p_tank = sum(self.tanks.values(), Fraction(0))
        self.p_empty = 1 - self.p_crate - self.p_tank
        self._landing = {}
        self._lows = {}
        self._free = {}

    def breaths(self, r):
        """Law of the breaths added by r tanks whose types are i.i.d. given that they are tanks."""
        law = {0: Fraction(1)}
        for _ in range(r):
            step = {}
            for a, pa in law.items():
                for value, p in self.tanks.items():
                    step[a + value] = step.get(a + value, 0) + pa * p / self.p_tank
            law = step
        return law

    def landing(self, empty, tanks_used):
        """{(crates, breaths added, tanks counted): probability} for one spin."""
        cached = self._landing.get((empty, tanks_used))
        if cached is not None:
            return cached
        room = self.tank_limit - tanks_used
        law = {}
        for c in range(empty + 1):
            for t in range(empty - c + 1):
                p = (math.comb(empty, c) * math.comb(empty - c, t)
                     * self.p_crate**c * self.p_tank**t * self.p_empty**(empty - c - t))
                if p == 0:
                    continue
                # Tank types are i.i.d. and independent of position, so the first r tanks in
                # cell order are r i.i.d. draws; the rest turn to Empty and change nothing.
                r = min(t, room)
                for a, pa in self.breaths(r).items():
                    law[(c, a, r)] = law.get((c, a, r), 0) + p * pa
        self._landing[(empty, tanks_used)] = law
        return law


def propagate(dive, start=None):
    """Push mass forward from the start state to absorption.

    Each live state (crates, clock, tanks used) carries its mass and the mass-weighted first and
    second moments of the board total, in multiples of the bet.
    """
    live = {start or (0, dive.clock, 0): (Fraction(1), Fraction(0), Fraction(0))}
    final = [Fraction(0)] * (CELLS + 1)
    spins = ea = ea2 = Fraction(0)
    mu, g = dive.mu, dive.grand
    while live:
        ahead = {}
        for (n, o, k), (mass, s1, s2) in live.items():
            spins += mass
            for (c, a, r), w in dive.landing(CELLS - n, k).items():
                x1 = c * mu
                x2 = c * dive.coin_m2 + c * (c - 1) * mu * mu
                q, t1, t2 = w * mass, w * (s1 + mass * x1), w * (s2 + 2 * s1 * x1 + mass * x2)
                n2, k2 = n + c, k + r
                o2 = dive.refill if dive.refill and c else o - 1 + a
                if n2 == CELLS or o2 == 0:
                    final[n2] += q
                    ea += t1
                    ea2 += t2
                    if n2 == CELLS:
                        ea += g * q
                        ea2 += 2 * g * t1 + g * g * q
                else:
                    m, f1, f2 = ahead.get((n2, o2, k2), (0, 0, 0))
                    ahead[(n2, o2, k2)] = (m + q, f1 + t1, f2 + t2)
        live = ahead
    return {
        "rtp": ea,
        "e_a2": ea2,
        "hit_frequency": 1 - final[0],
        "mean_spins": spins,
        "grand_probability": final[CELLS],
        "final_crate_probabilities": final,
    }


def by_crate_count(dive, final):
    """E[A] and E[A^2] from the final crate count alone, using i.i.d. coin values."""
    var = dive.coin_m2 - dive.mu**2
    en = sum(m * p for m, p in enumerate(final))
    en2 = sum(m * m * p for m, p in enumerate(final))
    pg, g = final[CELLS], dive.grand
    return (dive.mu * en + g * pg,
            en * var + dive.mu**2 * en2 + 2 * g * dive.mu * CELLS * pg + g * g * pg)


def binomial(n, q):
    return [math.comb(n, m) * q**m * (1 - q)**(n - m) for m in range(n + 1)]


def cross_checks(dive, values):
    """Second routes to the same numbers. Returns (name, agrees) pairs."""
    rtp, ea2 = by_crate_count(dive, values["final_crate_probabilities"])
    checks = [(f"{dive.key} rtp from the crate count law", rtp == values["rtp"]),
              (f"{dive.key} e_a2 from the crate count law", ea2 == values["e_a2"])]
    if dive.key == "Static":
        p = dive.p_crate
        q = 1 - (1 - p)**dive.clock
        checks.append(("Static crate count is Binomial(15, 1 - (1 - p)^6)",
                       binomial(CELLS, q) == values["final_crate_probabilities"]))
        spins = sum(1 - (1 - (1 - p)**t)**CELLS for t in range(dive.clock))
        checks.append(("Static mean spins as the sum of P(not full after t spins)",
                       spins == values["mean_spins"]))
    return checks


def lowest_new(dive, k, j):
    """The lowest cash values among k crates that land together, for a dive with j jettisons left.

    Returns [(lows, (P, M1, M2))]: lows holds the min(j, new cash crates) lowest new cash values in
    units, P is its probability given k crates, and M1, M2 are the P-weighted first and second
    moments of the total value of all k crates, in units. Everything comes from tails: with S_t
    the chance that one crate is tier t or above, all k crates are with chance S_t^k, and exactly
    one is tier a with the rest tier b or above (a < b) with chance k q_a S_b^(k-1). Jackpot tiers
    sit above every cash tier, so a jackpot is never one of the lowest cash values.
    """
    cached = dive._lows.get((k, j))
    if cached is not None:
        return cached
    # shortcut: the joint law stops at the two lowest new crates, so a jettison limit above 2
    # needs the third order statistic before this check can run.
    assert j <= 2, "the order statistics here stop at the two lowest crates"
    q, v, top = dive.tier_probs, dive.units, dive.cash_tiers
    tiers = len(q)
    s, t1, t2 = [Fraction(0)] * (tiers + 1), [Fraction(0)] * (tiers + 1), [Fraction(0)] * (tiers + 1)
    for t in reversed(range(tiers)):
        s[t], t1[t], t2[t] = s[t + 1] + q[t], t1[t + 1] + q[t] * v[t], t2[t + 1] + q[t] * v[t] ** 2

    def at_least(t, m):
        """m crates all of tier t or above."""
        return (s[t] ** m, m * t1[t] * s[t] ** max(m - 1, 0),
                m * t2[t] * s[t] ** max(m - 1, 0) + m * (m - 1) * t1[t] ** 2 * s[t] ** max(m - 2, 0))

    def one_then(a, b):
        """One crate of tier a and the other k - 1 of tier b or above, a < b."""
        p, m1, m2 = at_least(b, k - 1)
        return (k * q[a] * p, k * q[a] * (v[a] * p + m1), k * q[a] * (v[a] ** 2 * p + 2 * v[a] * m1 + m2))

    def minus(x, y):
        return tuple(a - b for a, b in zip(x, y))

    if j == 0:
        events = [((), at_least(0, k))]
    else:
        cash = [t for t in range(top) if q[t]]
        events = [((), at_least(top, k))]
        for a in cash:
            lowest = minus(at_least(a, k), at_least(a + 1, k))
            if j == 1:
                events.append(((v[a],), lowest))
                continue
            events.append(((v[a],), one_then(a, top)))
            events += [((v[a], v[b]), minus(one_then(a, b), one_then(a, b + 1))) for b in cash if b > a]
            events.append(((v[a], v[a]), minus(lowest, one_then(a, a + 1))))
    dive._lows[(k, j)] = events
    return events


def free_landing(dive, e, j, low):
    """One Free spin on e empty cells, with j jettisons left and lowest cash values low.

    Returns (d, [(crates landed, lowest values after the spin, w, m1, m2)]): w is the probability,
    m1 and m2 the w-weighted first and second moments of the value landed in units, all three
    whole numbers over 10^d. The crate count is Binomial(e, p) and the new lowest values come
    from lowest_new.
    """
    cached = dive._free.get((e, j, low))
    if cached is not None:
        return cached
    law = {}
    for k in range(e + 1):
        b = math.comb(e, k) * dive.p_crate**k * (1 - dive.p_crate)**(e - k)
        for new, (p, m1, m2) in (lowest_new(dive, k, j) if k else [((), (1, 0, 0))]):
            if p:
                key = (k, tuple(sorted(low + new))[:j])
                w, f1, f2 = law.get(key, (0, 0, 0))
                law[key] = (w + b * p, f1 + b * m1, f2 + b * m2)
    # A landing draw is over 10^6 and a tier draw over 10^5, so with values in units every entry
    # for e empty cells is a whole number over 10^(11 e).
    d = 11 * e
    rows = []
    for (k, after), xs in law.items():
        whole = [x * ten(d) for x in xs]
        assert all(x.denominator == 1 for x in whole), "landing law is not over a power of ten"
        rows.append((k, after, *map(int, whole)))
    dive._free[(e, j, low)] = d, rows
    return d, rows


@functools.cache
def ten(d):
    return 10**d


def add_scaled(table, key, d, *xs):
    """Add the whole numbers xs, all over 10^d, to table[key] = [d', numbers over 10^d'].

    Every probability in a round is a whole number over a power of ten, so I carry numerators as
    integers and line the exponents up. It stays exact and skips the gcd that every Fraction sum
    pays, which is most of the run time on numbers this long.
    """
    cur = table.get(key)
    if cur is None:
        table[key] = [d, *xs]
        return
    if d < cur[0]:
        xs = [x * ten(cur[0] - d) for x in xs]
    elif d > cur[0]:
        cur[:] = [d] + [x * ten(d - cur[0]) for x in cur[1:]]
    for i, x in enumerate(xs, 1):
        cur[i] += x


def scaled(entry, i=1, unit=1):
    return Fraction(entry[i], ten(entry[0]) * unit) if entry else Fraction(0)


def offered(o, j, low):
    return o == 1 and j > 0 and len(low) > 0


def propagate_free(dive, jettison, start=None):
    """Push mass forward through a Free round under one policy, from start to absorption.

    jettison(n, j, low) says whether the player jettisons at an offer. Each live state (crates,
    clock, jettisons left, lowest cash values) carries its mass and the mass-weighted first and
    second moments of the board total in units. Every step adds crates, lowers the clock or uses
    a jettison, so I visit states in that order, each once, and a state is reached at most once
    a round: its mass is the chance that a round reaches it.
    """
    n0, o0, j0, low0 = start or (0, dive.clock, dive.limit, ())
    live = {(j0, n0, o0): {low0: [0, 1, 0, 0]}}
    final, totals, occupancy = {}, {}, {}
    top = max(dive.clock, dive.refill, dive.jettison_refill)
    for j, n, o in itertools.product(range(j0, -1, -1), range(CELLS), range(top, 0, -1)):
        for low, (d, mass, s1, s2) in live.pop((j, n, o), {}).items():
            here = (n, o, j, low)
            if offered(o, j, low):
                occupancy[(n, j, low)] = Fraction(mass, ten(d))
                add_scaled(totals, "offers", d, mass)
                if jettison(n, j, low):
                    v = low[0]
                    add_scaled(totals, "jettisons", d, mass, v * mass)
                    s1, s2 = s1 - v * mass, s2 - 2 * v * s1 + v * v * mass
                    here = (n - 1, dive.jettison_refill, j - 1, low[1:])
            sn, so, sj, slow = here
            add_scaled(totals, "spins", d, mass, (CELLS - sn) * mass)
            dl, law = free_landing(dive, CELLS - sn, sj, slow)
            for k, after, w, m1, m2 in law:
                q, t1, t2 = w * mass, w * s1 + m1 * mass, w * s2 + 2 * m1 * s1 + m2 * mass
                n2, o2 = sn + k, dive.refill if k else so - 1
                if n2 == CELLS or o2 == 0:
                    add_scaled(final, n2, d + dl, q, t1, t2)
                else:
                    add_scaled(live.setdefault((sj, n2, o2), {}), after, d + dl, q, t1, t2)
    probs = [scaled(final.get(m)) for m in range(CELLS + 1)]
    g, pg, full = dive.grand, probs[CELLS], final.get(CELLS)
    rtp = sum(scaled(x, 2, 1000) for x in final.values()) + g * pg
    e_a2 = sum(scaled(x, 3, 10**6) for x in final.values()) + 2 * g * scaled(full, 2, 1000) + g * g * pg
    offers, jettisons = scaled(totals.get("offers")), scaled(totals.get("jettisons"))
    return {
        "rtp": rtp,
        "e_a2": e_a2,
        "sd": Fraction(math.sqrt(e_a2 - rtp**2)),
        "hit_frequency": 1 - probs[0],
        "mean_spins": scaled(totals.get("spins")),
        "grand_probability": pg,
        "final_crate_probabilities": probs,
        "mean_crates": sum(m * x for m, x in enumerate(probs)),
        "offers": offers,
        "jettisons": jettisons,
        "declined_share": 1 - jettisons / offers if offers else None,
        "occupancy": occupancy,
        "cells_spun": scaled(totals.get("spins"), 2),
        "value_jettisoned": scaled(totals.get("jettisons"), 2, 1000),
    }


def decision_states(dive):
    """Every (crates, jettisons left, lowest cash values) at which a jettison can be offered."""
    cash = sorted({u for u, q in zip(dive.units[:dive.cash_tiers], dive.tier_probs) if q})
    return [(n, j, low) for j in range(1, dive.limit + 1) for n in range(1, CELLS)
            for r in range(1, min(j, n) + 1) for low in itertools.combinations_with_replacement(cash, r)]


def action_values(dive):
    """Keep and Jettison values at every decision state, with optimal play afterwards.

    A top-down recursion with memo over the same landing law, kept apart from the forward pass.
    Each value is the expected award still to come, Grand included, in units as (d, whole number
    over 10^d). Returns ({(n, j, low): (keep, jettison)} in multiples of the bet, the value of a
    round from the empty board).
    """
    def bet(x):
        return Fraction(x[1], ten(x[0]) * 1000)

    @functools.cache
    def spin(n, o, j, low):
        dl, law = free_landing(dive, CELLS - n, j, low)
        total = {}
        for k, after, w, m1, m2 in law:
            n2, o2 = n + k, dive.refill if k else o - 1
            add_scaled(total, 0, dl, m1 + (w * dive.grand_units if n2 == CELLS else 0))
            if n2 < CELLS and o2:
                d2, v2 = turn(n2, o2, j, after)
                add_scaled(total, 0, dl + d2, w * v2)
        return tuple(total[0])

    @functools.cache
    def choices(n, j, low):
        d, x = spin(n - 1, dive.jettison_refill, j - 1, low[1:])
        return spin(n, 1, j, low), (d, x - low[0] * ten(d))

    @functools.cache
    def turn(n, o, j, low):
        if offered(o, j, low):
            keep, jettison = choices(n, j, low)
            return jettison if bet(jettison) > bet(keep) else keep
        return spin(n, o, j, low)

    values = {s: tuple(map(bet, choices(*s))) for s in decision_states(dive)}
    return values, bet(turn(0, dive.clock, dive.limit, ()))


def solve_free(dive):
    """Every policy pushed forward from the empty board, plus the decision table."""
    values, root = action_values(dive)
    best = {s: jettison > keep for s, (keep, jettison) in values.items()}
    policies = {
        "optimal": lambda n, j, low: best[(n, j, low)],
        "heuristic": lambda n, j, low: low[0] <= HEURISTIC_UNITS,
        "naive": lambda n, j, low: False,
        "always": lambda n, j, low: True,
    }
    results = {name: propagate_free(dive, rule) for name, rule in policies.items()}
    for name, r in results.items():
        assert sum(r["final_crate_probabilities"]) == 1, f"free {name}: mass lost"
    decisions = {s: {"keep": keep, "jettison": jettison, "action": "jettison" if best[s] else "keep",
                     "occupancy": results["optimal"]["occupancy"].get(s, Fraction(0)),
                     "occupancy_naive": results["naive"]["occupancy"].get(s, Fraction(0))}
                 for s, (keep, jettison) in values.items()}
    return results, decisions, root


def free_cross_checks(dive, results, decisions, root):
    """Second routes for Free. Returns (name, agrees) pairs."""
    p, g = dive.p_crate, dive.grand
    naive, optimal = results["naive"], results["optimal"]
    classic = propagate(dive)
    keys = REPORT_KEYS + ["final_crate_probabilities"]
    rtp, ea2 = by_crate_count(dive, naive["final_crate_probabilities"])
    gap = sum(row["occupancy_naive"] * (row["jettison"] - row["keep"])
              for row in decisions.values() if row["action"] == "jettison")
    restart = propagate(dive, start=(0, dive.jettison_refill, 0))["rtp"]
    last_cell = propagate(dive, start=(CELLS - 2, dive.jettison_refill, 0))["rtp"]
    checks = [
        ("Free optimal rtp forward equals the top-down value of the empty board", optimal["rtp"] == root),
        ("Free naive equals Classic rules on the same table", all(naive[k] == classic[k] for k in keys)),
        ("Free naive rtp from the crate count law", rtp == naive["rtp"]),
        ("Free naive e_a2 from the crate count law", ea2 == naive["e_a2"]),
        ("Free rtp(optimal) - rtp(naive) = sum of naive occupancy x jettison gain", gap == optimal["rtp"] - naive["rtp"]),
        ("Free 14-crate Keep = p (mu + Grand) at every such state",
         all(row["keep"] == p * (dive.mu + g) for (n, _, _), row in decisions.items() if n == CELLS - 1)),
        ("Free last jettison from one crate = -v + Classic from an empty board",
         all(row["jettison"] == restart - Fraction(low[0], 1000)
             for (n, j, low), row in decisions.items() if n == 1 and j == 1)),
        ("Free last jettison from 14 crates = -v + Classic from 13 crates",
         all(row["jettison"] == last_cell - Fraction(low[0], 1000)
             for (n, j, low), row in decisions.items() if n == CELLS - 1 and j == 1)),
    ]
    for name, r in results.items():
        crates = p * r["cells_spun"] - r["jettisons"]
        value = dive.mu * p * r["cells_spun"] - r["value_jettisoned"] + g * r["grand_probability"]
        checks.append((f"Free {name}: rtp and mean crates from crates landed less crates jettisoned",
                       crates == r["mean_crates"] and value == r["rtp"]))
    return checks


def decimal(x, places=12):
    sign = "-" if x < 0 else ""
    scaled = round(abs(x) * 10**places)
    return f"{sign}{scaled // 10**places}.{scaled % 10**places:0{places}d}"


def print_values(dive, values, exact):
    print(f"\n{dive.key}")
    rows = [(key, values[key]) for key in REPORT_KEYS]
    rows.insert(2, ("sd", None))
    rows += [(f"P(N={m})", p) for m, p in enumerate(values["final_crate_probabilities"])]
    for name, x in rows:
        if name == "sd":
            print(f"  {name:<20} {math.sqrt(values['e_a2'] - values['rtp']**2):.12f}")
            continue
        print(f"  {name:<20} {decimal(x)}" + (f"  {x}" if exact else ""))
    print(f"  {'reachable max':<20} {dive.max_units / 1000:g}x bet, cap {dive.cap_units / 1000:g}x")


def compare(dive, name, values):
    path = ROOT / "reports" / f"solve-{name}.json"
    if not path.exists():
        print(f"  {path.relative_to(ROOT).as_posix()} not found, nothing to compare yet")
        return []
    report = json.loads(path.read_text(encoding="utf-8"))
    failures = []
    for key in REPORT_KEYS:
        if abs(Fraction(report[key]) - values[key]) > TOLERANCE:
            failures.append(f"{name}: {key} is {report[key]!r} in the report, {decimal(values[key])} here")
    reported = report["final_crate_probabilities"]
    if len(reported) != CELLS + 1:
        failures.append(f"{name}: final_crate_probabilities has {len(reported)} entries, not 16")
    else:
        for m, (theirs, mine) in enumerate(zip(reported, values["final_crate_probabilities"])):
            if abs(Fraction(theirs) - mine) > TOLERANCE:
                failures.append(f"{name}: final_crate_probabilities[{m}] is {theirs!r} in the report, {decimal(mine)} here")
    sd = math.sqrt(values["e_a2"] - values["rtp"]**2)
    print(f"  report sd {report.get('sd')!r}, here {sd:.12f}")
    print(f"  {path.relative_to(ROOT).as_posix()}: " + ("matches" if not failures else f"{len(failures)} differences"))
    return failures


def print_free(dive, results, decisions, exact):
    print(f"\n{dive.key}")
    print(f"  {'':<20}" + "".join(f"{name:>17}" for name in results))
    rows = [(key, [r[key] for r in results.values()]) for key in FREE_KEYS]
    rows += [(f"P(N={m})", [r["final_crate_probabilities"][m] for r in results.values()]) for m in range(CELLS + 1)]
    for name, xs in rows:
        print(f"  {name:<20}" + "".join(f"{decimal(x):>17}" for x in xs))
    print(f"  {'reachable max':<20} {dive.max_units / 1000:g}x bet, cap {dive.cap_units / 1000:g}x")
    jettisons = {}
    for (n, j, low), row in decisions.items():
        if row["action"] == "jettison":
            jettisons.setdefault((j, low), []).append(n)
    print(f"  decision states {len(decisions)}, optimal play jettisons at {sum(map(len, jettisons.values()))}:")
    for (j, low), crates in sorted(jettisons.items()):
        print(f"    jettisons left {j}, lowest {list(low)}: crates {crates}")
    if exact:
        for name, r in results.items():
            for key in FREE_KEYS:
                if key != "sd":
                    print(f"  {name} {key} = {r[key]}")


def compare_free(name, results, decisions):
    path = ROOT / "reports" / f"solve-{name}.json"
    if not path.exists():
        print(f"  {path.relative_to(ROOT).as_posix()} not found, nothing to compare yet")
        return []
    report = json.loads(path.read_text(encoding="utf-8"))
    failures = []

    def differs(label, theirs, mine):
        if theirs is None:
            failures.append(f"{name}: {label} is missing from the report")
        elif abs(Fraction(theirs) - mine) > TOLERANCE:
            failures.append(f"{name}: {label} is {theirs!r} in the report, {decimal(mine)} here")

    for policy, mine in results.items():
        theirs = report.get("policies", {}).get(policy, {})
        for key in FREE_KEYS:
            differs(f"{policy} {key}", theirs.get(key), mine[key])
        reported = theirs.get("final_crate_probabilities", [])
        if len(reported) != CELLS + 1:
            failures.append(f"{name}: {policy} final_crate_probabilities has {len(reported)} entries, not 16")
        else:
            for m, (x, y) in enumerate(zip(reported, mine["final_crate_probabilities"])):
                differs(f"{policy} final_crate_probabilities[{m}]", x, y)

    rows = {(r["crates"], r["jettisons_left"], tuple(r["lowest"])): r for r in report.get("decisions", [])}
    if len(rows) != len(report.get("decisions", [])):
        failures.append(f"{name}: the report lists a decision state more than once")
    for key in sorted(decisions.keys() - rows.keys()):
        failures.append(f"{name}: decision state {key} is missing from the report")
    for key in sorted(rows.keys() - decisions.keys()):
        failures.append(f"{name}: decision state {key} in the report is not a decision state here")
    for key in sorted(rows.keys() & decisions.keys()):
        theirs, mine = rows[key], decisions[key]
        for field in DECISION_KEYS:
            differs(f"decision {key} {field}", theirs.get(field), mine[field])
        # My action is the argmax of my own values, so agreeing everywhere means the report's
        # table is a fixed point: no state gains by switching.
        if theirs.get("action") != mine["action"]:
            failures.append(f"{name}: decision {key} action is {theirs.get('action')!r} in the report, {mine['action']} here")
    print(f"  {path.relative_to(ROOT).as_posix()}: " + ("matches" if not failures else f"{len(failures)} differences"))
    return failures


def self_test(config):
    failures = []

    def check(name, ok):
        print(f"  {'ok  ' if ok else 'FAIL'} {name}")
        if not ok:
            failures.append(name)

    for table, weights in config["weightTables"].items():
        check(f"weight table {table} sums to 100,000", sum(weights) == 100_000)

    classic = Dive(config, "Classic")
    p, miss = classic.p_crate, 1 - classic.p_crate
    one_cell = propagate(classic, start=(CELLS - 1, 3, 0))
    full = 1 - miss**3
    check("Classic, one empty cell, 3 breaths: P(full) = 1 - (1 - p)^3",
          one_cell["grand_probability"] == full)
    check("Classic, one empty cell: P(stay at 14) = (1 - p)^3",
          one_cell["final_crate_probabilities"][CELLS - 1] == miss**3)
    check("Classic, one empty cell: mean spins = 1 + (1 - p) + (1 - p)^2",
          one_cell["mean_spins"] == 1 + miss + miss**2)
    # The start state carries a board total of 0, so only what is added from there is counted.
    check("Classic, one empty cell: expected award added = P(full) (mu + Grand)",
          one_cell["rtp"] == full * (classic.mu + classic.grand))
    last_breath = propagate(classic, start=(CELLS - 1, 1, 0))
    check("Classic, one empty cell, last breath: P(full) = p", last_breath["grand_probability"] == p)

    drift = Dive(config, "Static")
    q = 1 - (1 - drift.p_crate)**6
    values = propagate(drift)
    expected = sum(m * x for m, x in enumerate(values["final_crate_probabilities"])) / CELLS
    check("Drift: each cell is filled with probability 1 - (1 - p)^6", expected == q)
    check("Drift: final crate count is Binomial(15, q)",
          values["final_crate_probabilities"] == binomial(CELLS, q))

    tank = Dive(config, "Tank")
    check("Tank, one empty cell: a +2 tank adds 2 breaths with probability p(+2)",
          tank.landing(1, 0).get((0, 2, 1)) == tank.tanks[2])
    check("Tank, limit reached: no tank adds breaths",
          all(a == 0 for (_, a, _) in tank.landing(CELLS, tank.tank_limit)))
    one_left = tank.landing(3, tank.tank_limit - 1)
    no_crate = (tank.p_tank + tank.p_empty)**3 - tank.p_empty**3
    check("Tank, one tank left, three empty cells, no crate: +1 from the first tank only",
          one_left.get((0, 1, 1)) == no_crate * tank.tanks[1] / tank.p_tank)
    check("Tank, landing law sums to 1 for every empty count",
          all(sum(tank.landing(e, k).values()) == 1 for e in range(CELLS + 1) for k in range(4)))

    free = Dive(config, "Free")
    for k, j in itertools.product((1, 2, 3), range(free.limit + 1)):
        brute = {}
        for tiers in itertools.product(range(len(free.units)), repeat=k):
            prob = math.prod(free.tier_probs[t] for t in tiers)
            if prob:
                total = sum(free.units[t] for t in tiers)
                lows = tuple(sorted(free.units[t] for t in tiers if t < free.cash_tiers))[:j]
                a, b, c = brute.get(lows, (0, 0, 0))
                brute[lows] = (a + prob, b + prob * total, c + prob * total * total)
        formula = {lows: x for lows, x in lowest_new(free, k, j) if x[0]}
        check(f"Free, k = {k} crates, j = {j}: order statistics equal a full enumeration of tiers", formula == brute)

    p, mu, m2 = free.p_crate, free.mu * 1000, free.coin_m2 * 10**6

    def moments(e, j, low):
        d, law = free_landing(free, e, j, low)
        return tuple(Fraction(sum(row[i] for row in law), ten(d)) for i in (2, 3, 4))

    check("Free, landing law sums to 1 with the right value moments for every empty count",
          all(moments(e, j, low) == (1, e * p * mu, e * p * m2 + e * (e - 1) * p * p * mu * mu)
              for e in range(1, CELLS + 1) for j, low in ((0, ()), (1, (500,)), (2, (250, 1000)))))

    keep = propagate_free(free, lambda n, j, low: False, start=(CELLS - 1, 1, 2, (250, 250)))
    check("Free, 14 crates, Keep: one spin, full with probability p, adds p (mu + Grand)",
          (keep["offers"], keep["mean_spins"], keep["grand_probability"], keep["rtp"])
          == (1, 1, p, p * (free.mu + free.grand)))
    dump = propagate_free(free, lambda n, j, low: True, start=(CELLS - 1, 1, 1, (250,)))
    rest = propagate(free, start=(CELLS - 2, free.jettison_refill, 0))
    check("Free, 14 crates, Jettison: Classic from 13 crates and 2 breaths, less 0.25x",
          dump["rtp"] == rest["rtp"] - Fraction(1, 4) and dump["mean_spins"] == rest["mean_spins"])

    still = json.loads(json.dumps(config))
    still["dives"]["Free"]["landing"] = [{"outcome": "Crate", "numerator": 0}]
    calm = Dive(still, "Free")
    twice = propagate_free(calm, lambda n, j, low: True, start=(2, 1, 2, (250, 500)))
    check("Free, nothing lands: back-to-back jettisons of 0.25x then 0.5x, three spins, -0.75x",
          (twice["offers"], twice["jettisons"], twice["mean_spins"], twice["rtp"]) == (2, 2, 3, Fraction(-3, 4)))
    jackpots = propagate_free(calm, lambda n, j, low: True, start=(3, 1, 2, ()))
    check("Free, nothing lands: a board of jackpot coins only gets no offer and one spin",
          (jackpots["offers"], jackpots["mean_spins"]) == (0, 1))
    return failures


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--dives", default="classic,static,tank,free")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--exact", action="store_true", help="also print each value as a fraction")
    args = parser.parse_args()
    config = load_config()

    if args.self_test:
        failures = self_test(config)
        print(f"self-test: {len(failures)} failures")
        return 1 if failures else 0

    keys = {key.lower(): key for key in config["dives"]}
    failures, agreed, routes = [], 0, 0
    for name in args.dives.split(","):
        if name not in keys:
            print(f"unknown dive {name!r}, expected one of {', '.join(keys)}")
            return 2
        dive = Dive(config, keys[name])
        assert dive.max_units < dive.cap_units, f"{name}: reachable maximum reaches the cap"
        if dive.limit:
            results, decisions, root = solve_free(dive)
            print_free(dive, results, decisions, args.exact)
            checks = free_cross_checks(dive, results, decisions, root)
        else:
            values = propagate(dive)
            assert sum(values["final_crate_probabilities"]) == 1, f"{name}: mass lost"
            print_values(dive, values, args.exact)
            checks = cross_checks(dive, values)
        for check, ok in checks:
            routes += 1
            agreed += ok
            print(f"  {'agrees  ' if ok else 'DIFFERS '} {check}")
            if not ok:
                failures.append(check)
        failures += compare_free(name, results, decisions) if dive.limit else compare(dive, name, values)

    print(f"\nsecond routes: {agreed} of {routes} agree exactly")
    for failure in failures:
        print(f"FAIL {failure}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
