"""Writes the documents that quote the game's figures.

Each file in scripts/templates is prose with {{name}} placeholders. A name stands for a figure or a
table taken from config/dives.json, reports/solve-*.json, reports/simulate-*.json or
reports/pool/*/PoolReport.txt. A name that does not exist stops the script, so no figure in a
document is typed by hand. Edit the prose in the template, never in the written file.

    python -I scripts/generate_docs.py           write the documents
    python -I scripts/generate_docs.py --check   exit 1 if a document differs from what would be written
"""
import argparse
import json
import math
import re
import sys
from fractions import Fraction
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CELLS = 15
DIVES = [("classic", "Classic"), ("drift", "Static"), ("tank", "Tank")]
DOCS = {
    "readme.md": "README.md",
    "math.md": "docs/math.md",
    "game-design.md": "docs/game-design.md",
    "par-sheet.md": "docs/par-sheet.md",
}
TARGET_RTP = 0.96


def read_json(path):
    lines = path.read_text(encoding="utf-8").splitlines()
    return json.loads("\n".join(line for line in lines if not line.lstrip().startswith("//")))


def read_pool(path, free=False):
    """The numbers in the first lines of a pool report, which has no JSON form."""
    text = path.read_text(encoding="utf-8")
    patterns = {
        "tickets": r"^tickets\s+(\d+)$",
        "seed": r"^seed\s+(\d+)$",
        "valid": r"^valid\s+(\d+) of \d+$",
        "mean": r"^mean TotalWin\s+([\d.]+), standard error [\d.]+, 99% CI ([\d.]+) to ([\d.]+)$",
        "exact": r"^exact mean\s+([\d.]+), inside the interval: (yes|no)$",
    }
    if free:
        patterns["jettisons"] = r"^jettisons\s+([\d.]+) a ticket, exact ([\d.]+)$"
    found = {}
    for name, pattern in patterns.items():
        match = re.search(pattern, text, re.MULTILINE)
        if not match:
            sys.exit(f"{path.relative_to(ROOT)}: no line for {name}")
        found[name] = match.groups()
    return found


def percent(x, places):
    return f"{x * 100:.{places}f}%"


def fixed(x, places):
    return f"{x:.{places}f}"


def whole(x):
    return f"{round(x):,}"


def signed(z):
    text = f"{z:+.2f}"
    return "0.00" if float(text) == 0 else text


def power_of_ten(x):
    mantissa, exponent = f"{x:.1e}".split("e")
    return f"${mantissa} \\times 10^{{{int(exponent)}}}$"


def face(units):
    return f"{units / 1000:,g}x"


def table(headers, rows, left=1):
    """A Markdown table whose first `left` columns are left aligned and the rest right aligned."""
    rule = ["---" if i < left else "---:" for i in range(len(headers))]
    lines = [headers, rule, *rows]
    return "\n".join("| " + " | ".join(line) + " |" for line in lines)


def agree(what, written, recomputed):
    if abs(written - recomputed) > 1e-12:
        sys.exit(f"{what}: the report says {written!r} but the config gives {recomputed!r}. Run lab solve --all.")


def coin_units(config):
    jackpots = config["jackpots"]
    return config["cashLadder"] + [jackpots["mini"], jackpots["minor"], jackpots["major"]]


def tier_names(config):
    return [face(units) for units in config["cashLadder"]] + ["Mini", "Minor", "Major"]


def tank_values(spec):
    return [int(entry["outcome"].removeprefix("TankPlus")) for entry in spec["landing"] if entry["outcome"].startswith("TankPlus")]


def or_list(values):
    words = [str(value) for value in values]
    return " or ".join([", ".join(words[:-1]), words[-1]]) if len(words) > 1 else "".join(words)


def solve_facts(config, slug, spec, solve):
    """What the documents say about one dive from its exact solve alone, with its coin law checked."""
    numerators = {entry["outcome"]: entry["numerator"] for entry in spec["landing"]}
    p = numerators["Crate"] / 1_000_000
    final = solve["final_crate_probabilities"]
    grand = config["grand"] / 1000

    weights = config["weightTables"][spec["weightTable"]]
    coins = [(units / 1000, weight / 100_000) for units, weight in zip(coin_units(config), weights)]
    mean = sum(value * chance for value, chance in coins)
    agree(f"{slug} coin mean", solve["coin_mean"], mean)
    agree(f"{slug} coin variance", solve["coin_variance"], sum(chance * (value - mean) ** 2 for value, chance in coins))

    e2 = solve["e_a2"]
    # Free's Grand is too rare for one decimal, which would print its share of the RTP as nothing.
    grand_share = grand * solve["grand_probability"] / solve["rtp"]
    return {
        "name": spec["name"],
        "numerator": f"{numerators['Crate']:,}",
        "p": f"{p:g}",
        "clock": str(spec["startingClock"]),
        "refill": str(spec.get("refillTo", "")),
        "mu": fixed(solve["coin_mean"], 4),
        "var": fixed(solve["coin_variance"], 4),
        "rtp": percent(solve["rtp"], 4),
        "rtp_long": percent(solve["rtp"], 6),
        "gap": fixed(abs(solve["rtp"] - TARGET_RTP) * 100, 4),
        "sd": fixed(solve["sd"], 2),
        "sd_long": fixed(solve["sd"], 4),
        "e2": fixed(e2, 4),
        "hit": percent(solve["hit_frequency"], 2),
        "hit_long": percent(solve["hit_frequency"], 4),
        "nothing": percent(final[0], 2),
        "spins": fixed(solve["mean_spins"], 2),
        "spins_long": fixed(solve["mean_spins"], 6),
        "crates": fixed(solve["mean_crates"], 2),
        "crates_long": fixed(solve["mean_crates"], 4),
        "grand_odds": whole(1 / solve["grand_probability"]),
        "grand_p": f"{solve['grand_probability']:.4e}",
        "grand_share_rtp": percent(grand_share, 1 if grand_share >= 0.001 else 2),
        "grand_share_e2": percent(grand * grand * solve["grand_probability"] / e2, 1),
        "max": whole(solve["reachable_max"]),
    }


def load_dive(config, slug, key):
    """Everything the documents say about one dive, with its closed forms checked against the report."""
    spec = config["dives"][key]
    solve = read_json(ROOT / "reports" / f"solve-{key.lower()}.json")
    sim = read_json(ROOT / "reports" / f"simulate-{key.lower()}.json")
    pool = read_pool(ROOT / "reports" / "pool" / key.lower() / "PoolReport.txt")
    p = next(entry["numerator"] for entry in spec["landing"] if entry["outcome"] == "Crate") / 1_000_000
    final = solve["final_crate_probabilities"]

    clock = spec["startingClock"]
    limit = spec.get("tankLimit", 0)
    most = max(tank_values(spec), default=0)
    if slug == "classic":
        agree("Classic P(N=0) as (1 - p)^45", final[0], (1 - p) ** (CELLS * clock))
        states = CELLS * max(clock, spec["refillTo"])
    elif slug == "drift":
        q = 1 - (1 - p) ** clock
        agree("Drift mean crates as 15q", solve["mean_crates"], CELLS * q)
        for crates, chance in enumerate(final):
            agree(f"Drift P(N={crates}) as a binomial", chance, math.comb(CELLS, crates) * q**crates * (1 - q) ** (CELLS - crates))
        states = CELLS * clock
    else:
        states = CELLS * sum(clock + most * used for used in range(limit + 1))

    seen = sim["final_crate_counts"][CELLS]
    expected = solve["grand_probability"] * sim["rounds"]
    mean_award = sim["mean_award"]
    low, high = pool["mean"][1:]

    facts = solve_facts(config, slug, spec, solve)
    facts |= {
        "tank_limit": str(limit),
        "tank_breaths": or_list(tank_values(spec)),
        "breath_ceiling": str(clock + most * limit),
        "states": str(states),
        "spins_short": power_of_ten(clock - solve["mean_spins"]),
        "rounds": whole(sim["rounds"]),
        "seed": str(sim["seed"]),
        "sim_rtp": percent(mean_award["simulated"], 4),
        "sim_dist": f"{abs(mean_award['z']):.2f}",
        "sim_low": percent(mean_award["low99"], 4),
        "sim_high": percent(mean_award["high99"], 4),
        "sim_sd": fixed(sim["award_sd"], 4),
        "chi_crates": fixed(sim["final_crates"]["statistic"], 2),
        "chi_crates_limit": fixed(sim["final_crates"]["limit"], 2),
        "chi_crates_df": str(sim["final_crates"]["freedom"]),
        "buckets": str(len(sim["award_buckets"])),
        "chi_award": fixed(sim["award"]["statistic"], 2),
        "chi_award_limit": fixed(sim["award"]["limit"], 2),
        "chi_award_df": str(sim["award"]["freedom"]),
        "grands_seen": str(seen),
        "grands_expected": fixed(expected, 1),
        "tickets_checked": whole(sim["tickets_checked"]),
        "tickets_invalid": str(sim["tickets_invalid"]),
        "pool_tickets": whole(int(pool["tickets"][0])),
        "pool_seed": pool["seed"][0],
        "pool_valid": whole(int(pool["valid"][0])),
        "pool_mean": pool["mean"][0],
        "pool_low": low,
        "pool_high": high,
        "pool_exact": pool["exact"][0],
        "pool_inside": pool["exact"][1],
    }
    return solve, sim, spec, facts


POLICIES = [("optimal", "Best play"), ("heuristic", "Heuristic"), ("naive", "Naive"), ("always", "Always")]


def load_free(config):
    """Free Dive from its solve report, which holds four policies. Its figures are those of best play."""
    spec = config["dives"]["Free"]
    report = read_json(ROOT / "reports" / "solve-free.json")
    policies = report["policies"]
    solve = policies["optimal"] | {key: report[key] for key in ("reachable_max", "coin_mean", "coin_variance", "config_hash")}
    facts = solve_facts(config, "free", spec, solve)

    # Keeping 14 crates on the last breath is one spin of one cell, which fills the board with chance p.
    p = Fraction(spec["landing"][0]["numerator"], 1_000_000)
    for row in report["decisions"]:
        if row["crates"] == CELLS - 1:
            agree(f"free Keep at 14 crates as p (mu + Grand), {row['lowest']}", row["keep"],
                  float(p * (Fraction(solve["coin_mean"]) + Fraction(config["grand"], 1000))))

    # A state per crates, clock and jettisons left, and per list of the cheapest cash values, as long
    # as the jettisons left allow: there are C(m + c, c) such lists of up to m values over c cash coins.
    weights = config["weightTables"][spec["weightTable"]]
    cash = sum(1 for weight in weights[:len(config["cashLadder"])] if weight)
    clock = max(spec["startingClock"], spec["refillTo"], spec["jettisonRefillTo"])
    states = sum(math.comb(min(j, n) + cash, cash) * clock for j in range(spec["jettisonLimit"] + 1) for n in range(CELLS))

    facts |= {
        "limit": str(spec["jettisonLimit"]),
        "jettison_refill": str(spec["jettisonRefillTo"]),
        "floor": face(next(units for units, weight in zip(config["cashLadder"], weights) if weight)),
        "states": f"{states:,}",
        "offers_states": str(len(report["decisions"])),
        "declined": percent(policies["optimal"]["declined_share"], 1),
        "offers": fixed(policies["optimal"]["offers"], 2),
        "jettisons": fixed(policies["optimal"]["jettisons"], 2),
        "naive_gap": fixed((policies["optimal"]["rtp"] - policies["naive"]["rtp"]) * 100, 2),
    }
    for name, _ in POLICIES:
        facts[f"rtp_{name}"] = percent(policies[name]["rtp"], 4)

    # One simulation per policy, and one pool per policy a player can be exported with.
    sims = read_json(ROOT / "reports" / "simulate-free.json")["policies"]
    pools = {name: read_pool(ROOT / "reports" / "pool" / "free" / name / "PoolReport.txt", free=True) for name in POOLED}
    for name, _ in POLICIES:
        agree(f"free {name} rtp in the simulate report", sims[name]["mean_award"]["exact"], policies[name]["rtp"])
    for field in ("rounds", "seed", "reference_seed", "tickets_checked"):
        if len({sims[name][field] for name, _ in POLICIES}) != 1:
            sys.exit(f"the Free policies do not share one {field}")
    if len({(pool["tickets"], pool["seed"]) for pool in pools.values()}) != 1:
        sys.exit("the Free pools do not share one length and seed")
    best = sims["optimal"]["mean_award"]
    facts |= {
        "rounds": whole(sims["optimal"]["rounds"]),
        "seed": str(sims["optimal"]["seed"]),
        "reference_seed": str(sims["optimal"]["reference_seed"]),
        "sim_rtp": percent(best["simulated"], 4),
        "sim_dist": f"{abs(best['z']):.2f}",
        "tickets_checked": whole(sims["optimal"]["tickets_checked"]),
        "tickets_invalid": str(sum(sims[name]["tickets_invalid"] for name, _ in POLICIES)),
        "pool_tickets": whole(int(pools["optimal"]["tickets"][0])),
        "pool_seed": pools["optimal"]["seed"][0],
    }
    return solve, spec, facts, policies, sims, pools


# The policies a Free pool is exported with, as in a ticket a player could hold.
POOLED = ["optimal", "heuristic", "naive"]


def goal_percent(x):
    return "under 0.01%" if x < 0.00005 else percent(x, 2)


def load_goal(config, solves, specs):
    """The chance of reaching the goal with one bet kept, from reports/goal.json, with what the page shows from 1,000 checked against it."""
    path = ROOT / "reports" / "goal.json"
    report = read_json(path)
    names = {"hash": report["config_hash"], "goal.from": f"{report['start']:,.2f}", "goal.to": f"{report['goal']:,.2f}"}
    major = len(config["cashLadder"]) + 2
    rows = {}
    worst = {"residual": 0, "bound": 0, "longest": 0, "sweeps": 0, "factor": 0, "states": 0, "steps": 0}
    for slug, key in DIVES:
        dive = next(entry for entry in report["dives"] if entry["dive"] == key.lower())
        if [entry["bet"] for entry in dive["bets"]] != config["bets"]:
            sys.exit(f"{path.relative_to(ROOT)}: the bets of {slug} are not those of the config. Run lab goal.")
        final = solves[slug]["final_crate_probabilities"]
        w = config["weightTables"][specs[slug]["weightTable"]][major] / 100_000
        majors = sum(chance * (1 - (1 - w) ** crates) for crates, chance in enumerate(final))
        worst["sweeps"] = max(worst["sweeps"], dive["first_fall_sweeps"])
        worst["factor"] = max(worst["factor"], dive["factor_error"])
        for entry in dive["bets"]:
            bet, chance = entry["bet"], entry["from_start"]
            name = f"goal.{slug}.b{round(bet * 100)}"
            # The tenths of a percent the page shows from the start: those at one bet, and one more for each step reached on the lattice.
            units, at, tenths = round(report["start"] * 20 / bet), 20, entry["tenths"]["first"]
            for step in entry["tenths"]["steps"]:
                at += step
                if at > units:
                    break
                tenths += 1
            if abs(tenths - chance * 1000) > 0.5 + 1e-6:
                sys.exit(f"{path.relative_to(ROOT)}: {slug} at {bet:.2f} shows {tenths} tenths from the start, but the chance is {chance}")
            rounds = entry["rounds_from_start"]
            names |= {
                name: goal_percent(chance),
                f"{name}_long": percent(chance, 4),
                f"{name}_shown": f"{tenths / 10:.1f}%",
                f"{name}_rounds": whole(rounds),
                f"{name}_grands": fixed(rounds * solves[slug]["grand_probability"], 3),
                f"{name}_majors": fixed(rounds * majors, 2),
            }
            rows.setdefault(bet, []).append(goal_percent(chance))
            worst["residual"] = max(worst["residual"], entry["residual"])
            worst["bound"] = max(worst["bound"], entry["residual"] * entry["longest_run"])
            worst["longest"] = max(worst["longest"], entry["longest_run"])
            worst["states"] = max(worst["states"], entry["states"])
            worst["steps"] += len(entry["tenths"]["steps"])
        names[f"goal.{slug}.major_odds"] = whole(1 / majors) if majors else "never"

    names |= {
        "goal.table": table(["Bet", *(specs[slug]["name"] for slug, _ in DIVES)], [[f"{bet:.2f}", *row] for bet, row in rows.items()]),
        "goal.classic_table": table(
            ["Bet", "Chance from the start", "Mean rounds of a run", "Grands in a run", "Rounds with a Major in a run"],
            [[f"{bet:.2f}", names[f"goal.classic.b{round(bet * 100)}"], *(names[f"goal.classic.b{round(bet * 100)}_{column}"] for column in ("rounds", "grands", "majors"))]
             for bet in config["bets"]]),
        "goal.chips_classic": " and ".join([", ".join(names[f"goal.classic.b{round(bet * 100)}_shown"] for bet in config["bets"][:-1]),
                                            names[f"goal.classic.b{round(config['bets'][-1] * 100)}_shown"]]),
        "goal.residual": power_of_ten(worst["residual"]),
        "goal.bound": power_of_ten(worst["bound"]),
        "goal.longest": whole(worst["longest"]),
        "goal.sweeps": str(worst["sweeps"]),
        "goal.factor_error": power_of_ten(worst["factor"]),
        "goal.states": whole(worst["states"]),
        "goal.steps": whole(worst["steps"]),
        "goal.kb": str(round(len(path.read_text(encoding="utf-8").encode("utf-8")) / 1000)),
        "goal.tables": str(len(DIVES) * len(config["bets"])),
        # The smallest bet whose Grand reaches the goal from any balance that can pay it, and the Major in bets and at the largest bet.
        "goal.grand_reach": f"{report['goal'] / (config['grand'] / 1000):,.2f}",
        "goal.major": whole(config["jackpots"]["major"] / 1000),
        "goal.major_top": f"{config['jackpots']['major'] / 1000 * config['bets'][-1]:,.2f}",
    }
    return names


def free_checks_table(sims):
    def z(name, key):
        return signed(sims[name][key]["z"])

    def chi(test):
        return f"{fixed(test['statistic'], 2)} on {test['freedom']}, limit {fixed(test['limit'], 2)}"

    rows = [[label, percent(sims[name]["mean_award"]["exact"], 4), percent(sims[name]["mean_award"]["simulated"], 4),
             z(name, "mean_award"), z(name, "hit_frequency"), z(name, "mean_spins"), z(name, "jettisons"),
             chi(sims[name]["final_crates"]), chi(sims[name]["award"])] for name, label in POLICIES]
    return table(["Policy", "RTP, exact", "RTP, simulated", "Mean award", "Hit frequency", "Mean spins", "Jettisons a round",
                  "Final crates, chi-square", "Award against the second run, chi-square"], rows)


def free_pool_table(pools):
    labels = dict(POLICIES)
    rows = [[labels[name], whole(int(pool["valid"][0])), pool["mean"][0], pool["exact"][0], f"{pool['mean'][1]} to {pool['mean'][2]}",
             pool["jettisons"][0], pool["jettisons"][1]] for name, pool in pools.items()]
    return table(["Policy", "Valid tickets", "Mean win", "Exact", "99% interval", "Jettisons a ticket", "Exact"], rows)


def policy_table(policies):
    rows = [[label, percent(policies[name]["rtp"], 4), fixed(policies[name]["sd"], 2), percent(policies[name]["hit_frequency"], 2),
             fixed(policies[name]["mean_spins"], 2), fixed(policies[name]["offers"], 3), fixed(policies[name]["jettisons"], 3),
             percent(policies[name]["declined_share"], 1)] for name, label in POLICIES]
    return table(["Policy", "RTP", "SD, in bets", "Hit frequency", "Mean spins", "Offers a round", "Jettisons a round", "Offers declined"], rows)


def checks_table(sim):
    measures = [
        ("Mean award, as RTP", "mean_award", lambda x: percent(x, 4)),
        ("Hit frequency", "hit_frequency", lambda x: percent(x, 4)),
        ("Mean spins", "mean_spins", lambda x: fixed(x, 6)),
    ]
    rows = [[label, show(sim[key]["exact"]), show(sim[key]["simulated"]), signed(sim[key]["z"])] for label, key, show in measures]
    return table(["Measure", "Exact", "Simulated", "Difference in standard errors"], rows)


def build(config):
    """Every name a template may use, mapped to the text that replaces it."""
    names = {"version": config["version"], "cells": str(CELLS), "grand": f"{config['grand'] // 1000:,}",
             "cap": f"{config['cap'] // 1000:,}", "bets": ", ".join(f"{bet:.2f}" for bet in config["bets"]),
             "smallest_coin": face(config["cashLadder"][0])}
    solves, sims, specs = {}, {}, {}
    hashes = set()
    for slug, key in DIVES:
        solves[slug], sims[slug], specs[slug], facts = load_dive(config, slug, key)
        names.update({f"{slug}.{name}": value for name, value in facts.items()})
        hashes |= {solves[slug]["config_hash"], sims[slug]["config_hash"]}
    solves["free"], specs["free"], facts, policies, free_sims, pools = load_free(config)
    names.update({f"free.{name}": value for name, value in facts.items()})
    hashes |= {solves["free"]["config_hash"], *(sim["config_hash"] for sim in free_sims.values())}
    sims["free"] = free_sims["optimal"]
    goal = load_goal(config, solves, specs)
    hashes.add(goal.pop("hash"))
    names |= goal
    if len(hashes) != 1:
        sys.exit("the solve and simulate reports come from different configs. Run scripts/reproduce.sh.")
    names["hash"] = hashes.pop()
    for name in ("rounds", "seed", "pool_tickets", "pool_seed"):
        values = {names[f"{slug}.{name}"] for slug in [*(slug for slug, _ in DIVES), "free"]}
        if len(values) != 1:
            sys.exit(f"the dives do not share one {name}: {sorted(values)}")
        names[name] = values.pop()

    names["coins"] = coin_table(config)
    names["ladder"] = ladder_table(config)
    names["summary"] = summary_table(solves, sims, specs)
    for slug in [slug for slug, _ in DIVES] + ["free"]:
        names[f"figures.{slug}"] = figures_table(names, slug)
        names[f"distribution.{slug}"] = distribution_table(solves[slug])
        names[f"landing.{slug}"] = landing_table(specs[slug])
        names[f"weights.{slug}"] = weight_table(config, specs[slug])
        if slug != "free":
            names[f"checks.{slug}"] = checks_table(sims[slug])
    names["policies.free"] = policy_table(policies)
    names["checks.free"] = free_checks_table(free_sims)
    names["pools.free"] = free_pool_table(pools)
    return names


def coin_table(config):
    tables = list(config["weightTables"])
    rows = [[name, *(f"{config['weightTables'][t][tier]:,}" for t in tables)] for tier, name in enumerate(tier_names(config))]
    return table(["Coin", *(t.capitalize() for t in tables)], rows)


def ladder_table(config):
    units = coin_units(config) + [config["grand"]]
    kinds = ["Cash crate"] * len(config["cashLadder"]) + ["Mini jackpot", "Minor jackpot", "Major jackpot", "Grand"]
    return table(["Coin or prize", "Value, in bets", "Value, in units"], [[kind, face(u), f"{u:,}"] for kind, u in zip(kinds, units)])


def summary_table(solves, sims, specs):
    """One column per dive. Free's column is best play."""
    columns = [slug for slug, _ in DIVES] + ["free"]
    rows = [
        ("RTP, exact", lambda s, m: percent(s["rtp"], 4)),
        ("Standard deviation of a round, in bets", lambda s, m: fixed(s["sd"], 2)),
        ("Hit frequency", lambda s, m: percent(s["hit_frequency"], 2)),
        ("Mean spins", lambda s, m: fixed(s["mean_spins"], 2)),
        ("Mean crates on the final board", lambda s, m: fixed(s["mean_crates"], 2)),
        ("Grand, 1 in", lambda s, m: whole(1 / s["grand_probability"])),
        ("Reachable maximum, in bets", lambda s, m: whole(s["reachable_max"])),
        (f"RTP, simulated, {whole(sims['classic']['rounds'])} rounds, seed {sims['classic']['seed']}",
         lambda s, m: percent(m["mean_award"]["simulated"], 4)),
    ]
    return table(["", *(specs[slug]["name"] for slug in columns)], [[label, *(show(solves[c], sims[c]) for c in columns)] for label, show in rows])


def figures_table(names, slug):
    rows = [
        ("RTP", "rtp_long"), ("Distance from 96%, in percentage points", "gap"),
        ("Standard deviation of a round, in bets", "sd_long"), ("Second moment of the award, $E[A^2]$", "e2"),
        ("Hit frequency", "hit_long"), ("Chance a round pays nothing", "nothing"),
        ("Mean spins", "spins_long"), ("Mean crates on the final board", "crates_long"),
        ("Grand, 1 in", "grand_odds"), ("Grand, share of the RTP", "grand_share_rtp"),
        ("Reachable maximum, in bets", "max"), ("Coin mean, in bets", "mu"), ("Coin variance", "var"),
    ]
    return table(["Figure", "Value"], [[label, names[f"{slug}.{key}"]] for label, key in rows])


def distribution_table(solve):
    final = solve["final_crate_probabilities"]
    half = len(final) // 2
    rows = [[str(low), f"{final[low]:.8f}", str(low + half), f"{final[low + half]:.8f}"] for low in range(half)]
    return table(["Crates", "Probability", "Crates", "Probability"], rows, left=0)


def landing_table(spec):
    entries = [(entry["outcome"], entry["numerator"]) for entry in spec["landing"]]
    entries.append(("Empty", 1_000_000 - sum(n for _, n in entries)))
    labels = {"Crate": "Crate", "Empty": "Nothing", **{f"TankPlus{j}": f"Air tank +{j}" for j in (1, 2, 3)}}
    return table(["Outcome of an empty cell", "Numerator, out of 1,000,000", "Chance"],
                 [[labels[outcome], f"{n:,}", percent(n / 1_000_000, 4)] for outcome, n in entries])


def weight_table(config, spec):
    weights = config["weightTables"][spec["weightTable"]]
    rows = [[name, face(units), f"{units:,}", f"{weight:,}", percent(weight / 100_000, 3)]
            for name, units, weight in zip(tier_names(config), coin_units(config), weights)]
    return table(["Coin", "Value, in bets", "Value, in units", "Weight, out of 100,000", "Chance"], rows)


def render(template, names, source):
    def fill(match):
        if match.group(1) not in names:
            sys.exit(f"{source}: the name {match.group(1)!r} is not a figure or table")
        return names[match.group(1)]

    return re.sub(r"\{\{([a-z0-9_.]+)\}\}", fill, template)


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    names = build(read_json(ROOT / "config" / "dives.json"))

    stale = []
    for template_name, output in DOCS.items():
        source = f"scripts/templates/{template_name}"
        first, rest = (ROOT / source).read_text(encoding="utf-8").split("\n", 1)
        mark = f"<!-- Generated by scripts/generate_docs.py from {source}. Edit the template. -->"
        text = render(f"{first}\n{mark}\n{rest}", names, source)
        path = ROOT / output
        if args.check:
            if not path.exists() or path.read_text(encoding="utf-8") != text:
                stale.append(output)
        else:
            path.write_text(text, encoding="utf-8", newline="\n")
            print(f"wrote {output}")
    if stale:
        print("out of date: " + ", ".join(stale) + ". Run python -I scripts/generate_docs.py")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
