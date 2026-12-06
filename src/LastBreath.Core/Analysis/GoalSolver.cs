using System.Numerics;

namespace LastBreath.Core.Analysis;

// The chance of reaching the goal when the same bet is played every round until the balance reaches the goal or can no longer pay the bet.
// Money is on a lattice whose unit is a twentieth of the bet, so a round costs Cost = 20 units and pays k units with chance p_k, the award
// distribution of the solver. With h = 0 below the cost and h = 1 from the goal G up, the chance h solves
//
//     h(x) = Σ_k p_k h(x − c + k)   for c ≤ x < G,
//
// which is (I − K)h = t on the n = G − c states, with K Toeplitz: K(x, y) = p_{y − x + c}. A round loses at most the bet, so K has only c
// diagonals under its own and is dense above it. The symbol of I − K, a(z) = 1 − z^{-c} P(z), splits into a_−(z) = 1 − Σ_j γ_j z^{-j}, of
// degree c in 1/z, times a_+(z), a power series in z. γ_j is the chance that the first time the walk goes under its start, it lands j units
// under it. On the half-line I − K is then exactly T(a_+)T(a_−): a dense upper triangular Toeplitz matrix, applied by FFT, times a lower one
// with c bands, solved by substitution. Cutting it at the goal adds a correction of rank c, which the Woodbury formula takes out.
// The solve is direct, so its time does not grow with the number of rounds a run lasts, and a few steps of refinement against residuals
// from an FFT product with K remove the rounding.
public sealed class GoalSolver
{
    private readonly double[] _award;
    private readonly double[] _tail;
    private readonly double[] _ladder;
    private readonly double[] _up;
    private readonly double[] _upInverse;

    // award[k] is the chance of an award of k units, cost the units a round costs, and longest the largest goal that Solve will be asked for.
    public GoalSolver(double[] award, int cost, int longest)
    {
        if (cost < 1 || award.Length <= cost) throw new ArgumentException("the award must be able to reach the cost", nameof(award));
        _award = award;
        Cost = cost;

        _tail = new double[award.Length + 1];
        for (var k = award.Length - 1; k >= 0; k--) _tail[k] = _tail[k + 1] + award[k];

        (_ladder, LadderSteps) = Ladder(award, cost);
        (_up, FactorError) = Up(award, cost, _ladder);
        _upInverse = Inverse(_up, Math.Max(longest, 1));
    }

    public int Cost { get; }

    // How many sweeps the law of the first fall took to settle, and the largest coefficient left over when a(z) is divided by a_−(z).
    public int LadderSteps { get; }

    public double FactorError { get; }

    // The chance of reaching the goal from each balance in units, indexed from 0 to goal − 1. Below the cost it is 0. The right side is the chance
    // that one round from balance x lands on the goal or past it.
    public Result Solve(int goal, double tolerance = 1e-12) =>
        Solve(goal, x => goal - x + Cost < _tail.Length ? _tail[goal - x + Cost] : 0, tolerance);

    // The mean number of rounds a run lasts from each balance, which solves the same system with 1 on the right. Its largest value is the
    // norm of (I − K)⁻¹, so the error in the chance is at most that times the residual.
    public Result Rounds(int goal, double tolerance = 1e-12) => Solve(goal, _ => 1, tolerance * goal);

    private Result Solve(int goal, Func<int, double> right, double tolerance)
    {
        var c = Cost;
        var n = goal - c;
        if (n < 1) throw new ArgumentOutOfRangeException(nameof(goal), "the goal must be above the cost");
        if (n + c > _upInverse.Length) throw new ArgumentOutOfRangeException(nameof(goal), "the goal is longer than the solver was built for");

        var target = new double[n];
        for (var y = 0; y < n; y++) target[y] = right(y + c);

        // Z = S⁻¹E, column by column, where E holds the columns of T(a_+) past the cut. V = T(1/a_+) is the inverse of T(a_+), and
        // V T(a_+) = I gives V_n E without a product: (V_n E)(j, col) = −Σ_{d ≤ col} v_{n+d−j} u_{col−d}.
        var z = new double[c][];
        for (var col = 0; col < c; col++)
        {
            var w = new double[n];
            for (var j = 0; j < n; j++)
            {
                var sum = 0.0;
                for (var d = 0; d <= col && d < _up.Length; d++)
                    if (col - d < _up.Length) sum += _upInverse[n + d - j] * _up[col - d];
                w[j] = -sum;
            }
            z[col] = LowerSolve(w);
        }

        // The capacitance matrix I + F Z, with F the c rows of T(a_−) under the cut.
        var capacitance = new double[c, c];
        for (var col = 0; col < c; col++)
        {
            var fz = Below(z[col], n);
            for (var row = 0; row < c; row++) capacitance[row, col] = (row == col ? 1 : 0) + fz[row];
        }
        var lu = Lu(capacitance);

        // Each step solves for the residual of the last one. It stops under the tolerance, or when a step no longer halves the residual,
        // which is where the rounding of the FFT products is.
        var h = new double[n];
        var residual = target;
        var largest = double.PositiveInfinity;
        var steps = 0;
        while (true)
        {
            var correction = Apply(residual, n, z, lu);
            for (var y = 0; y < n; y++) h[y] += correction[y];
            steps++;
            residual = Residual(h, target, n);
            var now = residual.Max(Math.Abs);
            var stalled = now > largest / 2;
            largest = now;
            if (now <= tolerance || stalled || steps == 20) break;
        }

        var values = new double[goal];
        Array.Copy(h, 0, values, c, n);
        return new Result(values, largest, steps);
    }

    // The value at each balance, and the largest residual of the equations, measured by FFT, after the refinement steps.
    public sealed record Result(double[] Values, double Residual, int Steps);

    // The largest residual of h(x) = Σ_k p_k h(x − c + k) over every state, summed directly rather than by FFT, as an independent check.
    public double DirectResidual(double[] chance)
    {
        var goal = chance.Length;
        var c = Cost;
        var worst = 0.0;
        var gate = new object();
        Parallel.For(c, goal, () => 0.0, (x, _, local) =>
        {
            // Every award that lands at or past the goal counts 1, and every award that leaves the balance under the cost counts 0.
            var sum = goal - x + c < _tail.Length ? _tail[goal - x + c] : 0;
            var top = Math.Min(_award.Length, goal - x + c);
            var from = Math.Max(0, 2 * c - x);
            sum += Dot(_award, from, chance, x - c + from, top - from);
            return Math.Max(local, Math.Abs(sum - chance[x]));
        }, local => { lock (gate) worst = Math.Max(worst, local); });
        return worst;
    }

    private static double Dot(double[] a, int aFrom, double[] b, int bFrom, int length)
    {
        var sum = 0.0;
        if (length <= 0) return sum;
        var spanA = a.AsSpan(aFrom, length);
        var spanB = b.AsSpan(bFrom, length);
        var i = 0;
        if (Vector.IsHardwareAccelerated && length >= Vector<double>.Count)
        {
            var acc = Vector<double>.Zero;
            for (; i <= length - Vector<double>.Count; i += Vector<double>.Count)
                acc += new Vector<double>(spanA[i..]) * new Vector<double>(spanB[i..]);
            sum = Vector.Sum(acc);
        }
        for (; i < length; i++) sum += spanA[i] * spanB[i];
        return sum;
    }

    // One solve with the Woodbury formula: S⁻¹r − Z C⁻¹ F S⁻¹r, where S⁻¹ = T_n(a_−)⁻¹ T_n(1/a_+).
    private double[] Apply(double[] r, int n, double[][] z, (double[,] Lu, int[] Pivot) lu)
    {
        var x = LowerSolve(UpperApply(r, n));
        var coefficients = LuSolve(lu, Below(x, n));
        for (var col = 0; col < Cost; col++)
        {
            var k = coefficients[col];
            if (k == 0) continue;
            var column = z[col];
            for (var y = 0; y < n; y++) x[y] -= k * column[y];
        }
        return x;
    }

    // (F x)(row) = Σ_k l_{n+row−k} x_k over the last states, where l_0 = 1 and l_j = −γ_j.
    private double[] Below(double[] x, int n)
    {
        var c = Cost;
        var result = new double[c];
        for (var row = 0; row < c; row++)
        {
            var sum = 0.0;
            for (var j = row + 1; j <= c; j++)
            {
                var k = n + row - j;
                if (k >= 0) sum -= _ladder[j] * x[k];
            }
            result[row] = sum;
        }
        return result;
    }

    // T_n(a_−)⁻¹ w by forward substitution: z_i = w_i + Σ_j γ_j z_{i−j}.
    private double[] LowerSolve(double[] w)
    {
        var c = Cost;
        var result = new double[w.Length];
        for (var i = 0; i < w.Length; i++)
        {
            var sum = w[i];
            for (var j = 1; j <= c && j <= i; j++) sum += _ladder[j] * result[i - j];
            result[i] = sum;
        }
        return result;
    }

    // T_n(1/a_+) r: (V r)_j = Σ_{i ≥ j} v_{i−j} r_i, a correlation, by FFT.
    private double[] UpperApply(double[] r, int n)
    {
        var reversed = new double[n];
        for (var i = 0; i < n; i++) reversed[i] = r[n - 1 - i];
        var product = Convolve(_upInverse, n, reversed, n, n);
        var result = new double[n];
        for (var j = 0; j < n; j++) result[j] = product[n - 1 - j];
        return result;
    }

    // t − (I − K)h, with K h = Σ_k p_k h(y − c + k) by FFT.
    private double[] Residual(double[] h, double[] target, int n)
    {
        var c = Cost;
        var reversed = new double[n];
        for (var i = 0; i < n; i++) reversed[i] = h[n - 1 - i];
        var length = Math.Min(_award.Length, n + c);
        var product = Convolve(_award, length, reversed, n, n + c);
        var result = new double[n];
        for (var y = 0; y < n; y++) result[y] = target[y] - h[y] + product[n - 1 - y + c];
        return result;
    }

    // The law of the first fall under the start, γ_j for j = 1..c, by pushing the mass of one round down through the ladder until it lands
    // under 0. Starting from γ = 0, each sweep adds the walks that need one more ladder step, so γ rises to its limit and nothing cancels.
    // A sweep shrinks what is missing by about 1 − |drift| / E[fall], so the dives, which lose 0.8 units a round, settle in a few hundred.
    // A walk with no drift only creeps up, as 1 − 2/sweeps for a fair coin. After the last sweep the factor is off by the square of that,
    // because a(z) then has a double root at 1, and the refinement in Solve takes out the rest.
    private static (double[] Ladder, int Steps) Ladder(double[] award, int cost)
    {
        var ladder = new double[cost + 1];
        var mass = new double[award.Length];
        const int most = 20_000;
        for (var step = 1; step <= most; step++)
        {
            Array.Copy(award, mass, award.Length);
            for (var i = award.Length - 1; i >= cost; i--)
            {
                var m = mass[i];
                if (m == 0) continue;
                for (var j = 1; j <= cost; j++) mass[i - j] += m * ladder[j];
            }

            var change = 0.0;
            for (var j = 1; j <= cost; j++)
            {
                change = Math.Max(change, Math.Abs(mass[cost - j] - ladder[j]));
                ladder[j] = mass[cost - j];
            }
            if (change == 0) return (ladder, step);
        }
        return (ladder, most);
    }

    // a_+ = a / a_−, by dividing from the top, where the division is stable because the roots of a_− lie in the unit disk.
    private static (double[] Up, double Error) Up(double[] award, int cost, double[] ladder)
    {
        var top = award.Length - 1 - cost;
        double A(int s) => (s == 0 ? 1 : 0) - award[s + cost];
        var up = new double[top + 1];
        double U(int s) => s >= 0 && s <= top ? up[s] : 0;
        for (var s = top; s >= 0; s--)
        {
            var sum = A(s);
            for (var j = 1; j <= cost; j++) sum += ladder[j] * U(s + j);
            up[s] = sum;
        }

        var error = 0.0;
        for (var s = -cost; s < 0; s++)
        {
            var sum = A(s);
            for (var j = -s; j <= cost; j++) sum += ladder[j] * U(s + j);
            error = Math.Max(error, Math.Abs(sum));
        }
        return (up, error);
    }

    // The first terms of the power series 1/a_+(z), by Newton's iteration v ← v(2 − a_+ v), which doubles the terms that are right each time.
    private static double[] Inverse(double[] up, int terms)
    {
        var v = new[] { 1 / up[0] };
        while (v.Length < terms)
        {
            var length = Math.Min(2 * v.Length, terms);
            var e = Convolve(up, Math.Min(up.Length, length), v, v.Length, length);
            e[0] -= 1;
            var fix = Convolve(e, length, v, v.Length, length);
            var next = new double[length];
            for (var i = 0; i < length; i++) next[i] = (i < v.Length ? v[i] : 0) - fix[i];
            v = next;
        }
        return v;
    }

    // The first `length` terms of the product of a[..aLength] and b[..bLength].
    private static double[] Convolve(double[] a, int aLength, double[] b, int bLength, int length)
    {
        var size = 1;
        while (size < aLength + bLength - 1) size <<= 1;
        var aRe = new double[size];
        var aIm = new double[size];
        var bRe = new double[size];
        var bIm = new double[size];
        Array.Copy(a, aRe, aLength);
        Array.Copy(b, bRe, bLength);
        var (cos, sin) = Twiddles(size);
        Fft(aRe, aIm, cos, sin, false);
        Fft(bRe, bIm, cos, sin, false);
        for (var i = 0; i < size; i++)
        {
            var re = aRe[i] * bRe[i] - aIm[i] * bIm[i];
            aIm[i] = aRe[i] * bIm[i] + aIm[i] * bRe[i];
            aRe[i] = re;
        }
        Fft(aRe, aIm, cos, sin, true);
        var result = new double[length];
        for (var i = 0; i < length && i < size; i++) result[i] = aRe[i] / size;
        return result;
    }

    private static (double[] Cos, double[] Sin) Twiddles(int size)
    {
        var cos = new double[size / 2];
        var sin = new double[size / 2];
        for (var k = 0; k < size / 2; k++)
        {
            var angle = 2 * Math.PI * k / size;
            cos[k] = Math.Cos(angle);
            sin[k] = Math.Sin(angle);
        }
        return (cos, sin);
    }

    // An iterative radix-2 FFT in place. The inverse leaves out the division by the size.
    private static void Fft(double[] re, double[] im, double[] cos, double[] sin, bool inverse)
    {
        var size = re.Length;
        for (int i = 1, j = 0; i < size; i++)
        {
            var bit = size >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (var length = 2; length <= size; length <<= 1)
        {
            var half = length >> 1;
            var stride = size / length;
            for (var start = 0; start < size; start += length)
            {
                for (var k = 0; k < half; k++)
                {
                    var wr = cos[k * stride];
                    var wi = inverse ? sin[k * stride] : -sin[k * stride];
                    var a = start + k;
                    var b = a + half;
                    var xr = re[b] * wr - im[b] * wi;
                    var xi = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                }
            }
        }
    }

    // LU with partial pivoting of the small capacitance matrix.
    private static (double[,] Lu, int[] Pivot) Lu(double[,] matrix)
    {
        var size = matrix.GetLength(0);
        var lu = (double[,])matrix.Clone();
        var pivot = Enumerable.Range(0, size).ToArray();
        for (var k = 0; k < size; k++)
        {
            var best = k;
            for (var i = k + 1; i < size; i++)
                if (Math.Abs(lu[i, k]) > Math.Abs(lu[best, k])) best = i;
            if (best != k)
            {
                for (var j = 0; j < size; j++) (lu[k, j], lu[best, j]) = (lu[best, j], lu[k, j]);
                (pivot[k], pivot[best]) = (pivot[best], pivot[k]);
            }
            for (var i = k + 1; i < size; i++)
            {
                lu[i, k] /= lu[k, k];
                for (var j = k + 1; j < size; j++) lu[i, j] -= lu[i, k] * lu[k, j];
            }
        }
        return (lu, pivot);
    }

    private static double[] LuSolve((double[,] Lu, int[] Pivot) factor, double[] b)
    {
        var (lu, pivot) = factor;
        var size = b.Length;
        var x = new double[size];
        for (var i = 0; i < size; i++)
        {
            var sum = b[pivot[i]];
            for (var j = 0; j < i; j++) sum -= lu[i, j] * x[j];
            x[i] = sum;
        }
        for (var i = size - 1; i >= 0; i--)
        {
            var sum = x[i];
            for (var j = i + 1; j < size; j++) sum -= lu[i, j] * x[j];
            x[i] = sum / lu[i, i];
        }
        return x;
    }
}
