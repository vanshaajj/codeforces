// Multi-Agent Collaboration Routing  --  C# for Mono 6.8 (mcs), C# 7 only.
// Build:  mcs -optimize+ Solution.cs -out:Solution.exe        Run: mono Solution.exe < in > out
//
// Method
//  1. Cost identity:  Cost = const + sum over pairs (a before b) O[a]*Pin[b]  -> O(1) move deltas via prefix sums.
//  2. Propagate precedence into the position windows, then build a start order with a
//     Smith-rule greedy (low O/Pin first) that is kept feasible with an exact EDF test.
//  3. If Cost > B: anneal on cost only until Cost <= B.
//  4. Main simulated annealing on  ln(Q+G) - Cost/B - 0.002*E - lambda*max(0,Cost-B)/B
//     (this is exactly ln of the score), moves = adjacent-block swap (or-opt, block <= 3, any distance)
//     and 2-element exchange. Window/precedence feasibility is checked only for moves that pass the
//     Metropolis test. Best budget-feasible order is tracked; final polish restarts from it.
//  5. The answer is re-verified from scratch before printing.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Collections.Generic;

public static class Program
{
    // ---------------- tunables (can be overridden by argv for experiments) ----------------
    static double TIME_MS = 4000.0;   // MAX search time in ms (statement limit = 5000). Use ~150 if you need a 200 ms run.
    static double T0F = 0.3;          // start temperature  = T0F * mean|dJ| of random moves
    static double T1F = 0.06;        // end temperature    = T1F * mean|dJ|
    static double LAM0 = 10.0, LAM1 = 150.0; // penalty weight on budget violation (start -> end)
    static double P_SWAP = 0.1;      // share of 2-element exchange moves
    static double P_BIG = 0.1;        // share of block moves where BOTH blocks are long (segment exchange)
    static double POLISH = 0.07;      // last share of time: low-temperature restart from best
    static bool VERBOSE = false;

    // ---------------- instance ----------------
    static int N;
    static long L0, B, Qtot;
    static long[] O, Pin, Pout;
    static int[] Sm, Rm;               // thousandths, flattened N*N
    static long[] SR;                  // packed (S<<24 | R), stride N+1 with a zero sentinel row/col N
    static int[] lo, hi;               // 0-based position windows (as given)
    static int[] lo2, hi2;             // windows after precedence propagation
    static int[] sStart, sList, pStart, pList;

    // ---------------- state ----------------
    static int[] perm, pos, bestPerm, tmp;
    static long[] PO, PP;              // prefix sums of O and Pin along perm (PO[k] = sum of first k)
    static long curG, curE, curC;
    static double bestTrue = double.NegativeInfinity;
    static bool haveBest = false;
    static ulong rngState = 88172645463325252UL;
    static int[] logDist;              // log-uniform lengths in [1, N]
    const int LD = 1024;

    // ---------------- input ----------------
    static byte[] data; static int dlen, ptr;
    static long ReadLong()
    {
        while (ptr < dlen && data[ptr] <= 32) ptr++;
        long v = 0;
        while (ptr < dlen && data[ptr] >= (byte)'0' && data[ptr] <= (byte)'9') { v = v * 10 + (data[ptr] - '0'); ptr++; }
        return v;
    }
    static int ReadReal1000()
    {
        while (ptr < dlen && data[ptr] <= 32) ptr++;
        int ip = 0;
        while (ptr < dlen && data[ptr] >= (byte)'0' && data[ptr] <= (byte)'9') { ip = ip * 10 + (data[ptr] - '0'); ptr++; }
        int frac = 0, fd = 0;
        if (ptr < dlen && data[ptr] == (byte)'.')
        {
            ptr++;
            while (ptr < dlen && data[ptr] >= (byte)'0' && data[ptr] <= (byte)'9')
            {
                if (fd < 3) { frac = frac * 10 + (data[ptr] - '0'); fd++; }
                ptr++;
            }
        }
        while (fd < 3) { frac *= 10; fd++; }
        return ip * 1000 + frac;
    }
    static void ReadInput()
    {
        Stream st = Console.OpenStandardInput();
        byte[] buf = new byte[1 << 20]; int len = 0;
        while (true)
        {
            if (len == buf.Length) Array.Resize(ref buf, buf.Length * 2);
            int r = st.Read(buf, len, buf.Length - len);
            if (r <= 0) break;
            len += r;
        }
        data = buf; dlen = len; ptr = 0;
        N = (int)ReadLong(); L0 = ReadLong(); B = ReadLong();
        O = new long[N]; Pin = new long[N]; Pout = new long[N];
        Qtot = 0;
        for (int i = 0; i < N; i++)
        {
            Qtot += ReadReal1000();
            O[i] = ReadLong(); Pin[i] = ReadLong(); Pout[i] = ReadLong();
        }
        Sm = new int[N * N]; Rm = new int[N * N];
        for (int i = 0; i < N * N; i++) Sm[i] = ReadReal1000();
        for (int i = 0; i < N * N; i++) Rm[i] = ReadReal1000();
        SR = new long[(N + 1) * (N + 1)];
        for (int i = 0; i < N; i++) for (int j = 0; j < N; j++) SR[i * (N + 1) + j] = ((long)Sm[i * N + j] << 24) + Rm[i * N + j];
        int M = (int)ReadLong();
        int[] eu = new int[M], ev = new int[M];
        for (int i = 0; i < M; i++) { eu[i] = (int)ReadLong() - 1; ev[i] = (int)ReadLong() - 1; }
        lo = new int[N]; hi = new int[N];
        for (int i = 0; i < N; i++) { lo[i] = (int)ReadLong() - 1; hi[i] = (int)ReadLong() - 1; }
        // CSR adjacency
        sStart = new int[N + 1]; pStart = new int[N + 1];
        for (int i = 0; i < M; i++) { sStart[eu[i] + 1]++; pStart[ev[i] + 1]++; }
        for (int i = 0; i < N; i++) { sStart[i + 1] += sStart[i]; pStart[i + 1] += pStart[i]; }
        sList = new int[M]; pList = new int[M];
        int[] sf = new int[N], pf = new int[N];
        for (int i = 0; i < M; i++)
        {
            sList[sStart[eu[i]] + sf[eu[i]]++] = ev[i];
            pList[pStart[ev[i]] + pf[ev[i]]++] = eu[i];
        }
    }

    // ---------------- constructive start ----------------
    static int[] sortedByLo2;
    static int[] heap; static int heapSize;
    static void HeapPush(int v)
    {
        int i = heapSize++;
        while (i > 0) { int p = (i - 1) >> 1; if (heap[p] <= v) break; heap[i] = heap[p]; i = p; }
        heap[i] = v;
    }
    static int HeapPop()
    {
        int top = heap[0]; int v = heap[--heapSize]; int i = 0;
        while (true)
        {
            int c = 2 * i + 1; if (c >= heapSize) break;
            if (c + 1 < heapSize && heap[c + 1] < heap[c]) c++;
            if (heap[c] >= v) break;
            heap[i] = heap[c]; i = c;
        }
        if (heapSize > 0) heap[i] = v;
        return top;
    }
    // exact EDF test: can all not-done jobs fill positions start..N-1 inside their propagated windows?
    static bool EdfFeasible(int start, bool[] done)
    {
        heapSize = 0; int idx = 0;
        for (int t = start; t < N; t++)
        {
            while (idx < N)
            {
                int j = sortedByLo2[idx];
                if (done[j]) { idx++; continue; }
                int rel = lo2[j] > start ? lo2[j] : start;
                if (rel > t) break;
                HeapPush(hi2[j]); idx++;
            }
            if (heapSize == 0) return false;
            if (HeapPop() < t) return false;
        }
        return true;
    }
    sealed class SmithCmp : IComparer<int>
    {
        public int Compare(int a, int b)
        {
            long x = O[a] * Pin[b], y = O[b] * Pin[a];
            if (x != y) return x < y ? -1 : 1;
            if (hi2[a] != hi2[b]) return hi2[a] < hi2[b] ? -1 : 1;
            return a < b ? -1 : (a > b ? 1 : 0);
        }
    }
    static int[] Construct()
    {
        // propagate precedence into windows (Kahn order)
        int[] indeg = new int[N]; int[] topo = new int[N]; int tc = 0;
        for (int i = 0; i < N; i++) indeg[i] = pStart[i + 1] - pStart[i];
        for (int i = 0; i < N; i++) if (indeg[i] == 0) topo[tc++] = i;
        for (int h = 0; h < tc; h++)
        {
            int u = topo[h];
            for (int e = sStart[u]; e < sStart[u + 1]; e++) { int v = sList[e]; if (--indeg[v] == 0) topo[tc++] = v; }
        }
        lo2 = (int[])lo.Clone(); hi2 = (int[])hi.Clone();
        for (int h = 0; h < tc; h++)
        {
            int u = topo[h];
            for (int e = sStart[u]; e < sStart[u + 1]; e++) { int v = sList[e]; if (lo2[v] < lo2[u] + 1) lo2[v] = lo2[u] + 1; }
        }
        for (int h = tc - 1; h >= 0; h--)
        {
            int u = topo[h];
            for (int e = sStart[u]; e < sStart[u + 1]; e++) { int v = sList[e]; if (hi2[u] > hi2[v] - 1) hi2[u] = hi2[v] - 1; }
        }
        sortedByLo2 = new int[N];
        for (int i = 0; i < N; i++) sortedByLo2[i] = i;
        Array.Sort(sortedByLo2, (x, y) => lo2[x] != lo2[y] ? lo2[x].CompareTo(lo2[y]) : x.CompareTo(y));
        heap = new int[N + 2];

        bool[] done = new bool[N]; int[] rem = new int[N]; int[] res = new int[N]; int[] cand = new int[N];
        for (int i = 0; i < N; i++) rem[i] = pStart[i + 1] - pStart[i];
        SmithCmp cmp = new SmithCmp();
        for (int k = 0; k < N; k++)
        {
            int cc = 0;
            for (int x = 0; x < N; x++) if (!done[x] && rem[x] == 0 && lo2[x] <= k) cand[cc++] = x;
            if (cc == 0) return null;
            Array.Sort(cand, 0, cc, cmp);
            int pick = -1;
            for (int c = 0; c < cc; c++)
            {
                int x = cand[c];
                if (hi2[x] < k) continue;
                done[x] = true;
                bool ok = EdfFeasible(k + 1, done);
                if (ok) { pick = x; break; }
                done[x] = false;
            }
            if (pick < 0)
            {   // fall back to earliest deadline (always extendable if an order exists)
                int bx = cand[0];
                for (int c = 1; c < cc; c++) if (hi2[cand[c]] < hi2[bx]) bx = cand[c];
                pick = bx; done[pick] = true;
            }
            res[k] = pick;
            for (int e = sStart[pick]; e < sStart[pick + 1]; e++) rem[sList[e]]--;
        }
        return res;
    }

    // ---------------- state helpers ----------------
    static void InitState(int[] p)
    {
        if (!ReferenceEquals(p, perm)) Array.Copy(p, perm, N);
        PO[0] = 0; PP[0] = 0; long g = 0, e = 0, c = 0;
        for (int k = 0; k < N; k++)
        {
            int a = perm[k]; pos[a] = k;
            PO[k + 1] = PO[k] + O[a]; PP[k + 1] = PP[k] + Pin[a];
            c += Pin[a] * (L0 + PO[k]) + Pout[a] * O[a];
            if (k > 0) { g += Sm[perm[k - 1] * N + a]; e += Rm[perm[k - 1] * N + a]; }
        }
        curG = g; curE = e; curC = c;
    }
    static bool Verify(int[] p, out long cost)
    {
        cost = 0;
        if (p == null || p.Length != N) return false;
        int[] ps = new int[N]; for (int i = 0; i < N; i++) ps[i] = -1;
        for (int k = 0; k < N; k++) { if (p[k] < 0 || p[k] >= N || ps[p[k]] >= 0) return false; ps[p[k]] = k; }
        for (int i = 0; i < N; i++) if (ps[i] < lo[i] || ps[i] > hi[i]) return false;
        for (int u = 0; u < N; u++) for (int e = sStart[u]; e < sStart[u + 1]; e++) if (ps[u] >= ps[sList[e]]) return false;
        long T = L0;
        for (int k = 0; k < N; k++) { int a = p[k]; cost += Pin[a] * T + Pout[a] * O[a]; T += O[a]; }
        return cost <= B;
    }

    // mean |dJ| of random block swaps (feasibility ignored) - used to scale temperatures
    static double SampleScale(bool costOnly)
    {
        double invB = 1.0 / B; double sum = 0; int cnt = 0;
        ulong rs = 123456789UL;
        for (int it = 0; it < 4000; it++)
        {
            rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
            uint r1 = (uint)((rs * 2685821657736338717UL) >> 32);
            rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
            uint r2 = (uint)((rs * 2685821657736338717UL) >> 32);
            if (N < 2) break;
            int lu = 1 + (int)(r1 % (uint)Math.Min(3, N - 1));
            int lv = 1 + (int)(r2 % (uint)Math.Min(40, N - lu));
            rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
            uint r3 = (uint)((rs * 2685821657736338717UL) >> 32);
            int a = (int)(r3 % (uint)(N - lu - lv + 1)); int c = a + lu + lv - 1;
            int p = a > 0 ? perm[a - 1] : -1, r = c < N - 1 ? perm[c + 1] : -1;
            int u1 = perm[a], ul = perm[a + lu - 1], v1 = perm[a + lu], vl = perm[c];
            long dC = (PO[c + 1] - PO[a + lu]) * (PP[a + lu] - PP[a]) - (PO[a + lu] - PO[a]) * (PP[c + 1] - PP[a + lu]);
            double dJ;
            if (costOnly) dJ = -dC * invB;
            else
            {
                long dG = -(p >= 0 ? Sm[p * N + u1] : 0) - Sm[ul * N + v1] - (r >= 0 ? Sm[vl * N + r] : 0)
                          + (p >= 0 ? Sm[p * N + v1] : 0) + Sm[vl * N + u1] + (r >= 0 ? Sm[ul * N + r] : 0);
                long dE = -(p >= 0 ? Rm[p * N + u1] : 0) - Rm[ul * N + v1] - (r >= 0 ? Rm[vl * N + r] : 0)
                          + (p >= 0 ? Rm[p * N + v1] : 0) + Rm[vl * N + u1] + (r >= 0 ? Rm[ul * N + r] : 0);
                dJ = Math.Log((double)(Qtot + curG + dG + 1) / (double)(Qtot + curG + 1)) - dC * invB - 2e-6 * dE;
            }
            sum += Math.Abs(dJ); cnt++;
        }
        double m = cnt > 0 ? sum / cnt : 1e-3;
        if (m < 1e-9) m = 1e-9;
        return m;
    }

    // ---------------- simulated annealing ----------------
    static long moves, accepted;
    static void Anneal(long beginTick, long endTick, double T0, double T1, double lam0, double lam1,
                       bool costOnly, bool stopWhenFeasible)
    {
        int n = N;
        int[] perm = Program.perm, pos = Program.pos, tmp = Program.tmp, bestPerm = Program.bestPerm;
        long[] PO = Program.PO, PP = Program.PP, O = Program.O, Pin = Program.Pin;
        int[] Sm = Program.Sm, Rm = Program.Rm, lo = Program.lo, hi = Program.hi;
        int[] sStart = Program.sStart, sList = Program.sList, pStart = Program.pStart, pList = Program.pList;
        int[] logDist = Program.logDist;
        long[] SR = Program.SR; int n1 = n + 1;
        long G = curG, E = curE, C = curC, Bl = B, Q0 = Qtot;
        double invB = 1.0 / (double)B;
        double invQG = 1.0 / (double)(Qtot + curG + 1);
        double T = T0, lam = lam0;
        double ratioT = T1 / T0, ratioL = lam0 > 0 ? lam1 / lam0 : 1.0;
        double span = (double)(endTick - beginTick); if (span < 1) span = 1;
        ulong rs = rngState;
        long iter = 0; long mv = 0, acc = 0;
        double pSwap = P_SWAP;
        uint swapThr = (uint)(pSwap * 4294967295.0);
        uint bigThr = (uint)(P_BIG * 4294967295.0);
        double invU32 = 1.0 / 4294967296.0;

        while (true)
        {
            if ((iter++ & 127) == 0)
            {
                long now = Stopwatch.GetTimestamp();
                if (now >= endTick) break;
                if (stopWhenFeasible && C <= Bl) break;
                double fr = (now - beginTick) / span; if (fr < 0) fr = 0; if (fr > 1) fr = 1;
                T = T0 * Math.Pow(ratioT, fr);
                lam = lam0 * Math.Pow(ratioL, fr);
            }
            mv++;
            rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
            uint r0 = (uint)((rs * 2685821657736338717UL) >> 32);
            rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
            uint r1 = (uint)((rs * 2685821657736338717UL) >> 32);
            rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
            uint r2 = (uint)((rs * 2685821657736338717UL) >> 32);
            rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
            uint r3 = (uint)((rs * 2685821657736338717UL) >> 32);

            bool isSwap = (n >= 3) && (r0 < swapThr);
            long dG, dE, dC;
            int a = 0, lu = 0, lv = 0, c = 0, i = 0, j = 0;

            if (isSwap)
            {
                i = (int)(((ulong)r1 * (ulong)(n - 2)) >> 32);          // 0..n-3
                int maxg = n - 1 - i - 2;                              // >= 0
                int g = logDist[(int)(r2 & (LD - 1))] - 1;
                if (g > maxg) g = (int)(((ulong)r3 * (ulong)(maxg + 1)) >> 32);
                j = i + 2 + g;
                int pa = perm[i], pb = perm[j];
                int p = i > 0 ? perm[i - 1] : n, m1 = perm[i + 1], m2 = perm[j - 1], r = j < n - 1 ? perm[j + 1] : n;
                if (costOnly) { dG = 0; dE = 0; }
                else
                {
                    long D = -SR[p * n1 + pa] - SR[pa * n1 + m1] - SR[m2 * n1 + pb] - SR[pb * n1 + r]
                             + SR[p * n1 + pb] + SR[pb * n1 + m1] + SR[m2 * n1 + pa] + SR[pa * n1 + r];
                    dE = ((D + 8388608L) & 16777215L) - 8388608L; dG = (D - dE) >> 24;
                }
                long SO = PO[j] - PO[i + 1], SP = PP[j] - PP[i + 1];
                dC = Pin[pa] * (O[pb] + SO) - Pin[pb] * (O[pa] + SO) + SP * (O[pb] - O[pa]);
            }
            else
            {
                if (n < 2) break;
                uint rr = r1 & 1023u;
                int sm = rr < 560 ? 1 : (rr < 820 ? 2 : 3);
                if (sm > n - 1) sm = n - 1;
                int big;
                if ((r2 & 7) < 3) big = 1 + (int)(((ulong)r3 * (ulong)Math.Min(4, n - sm)) >> 32);
                else big = logDist[(int)((r2 >> 3) & (LD - 1))];
                if (big > n - sm) big = 1 + (int)(((ulong)r3 * (ulong)(n - sm)) >> 32);
                if ((r1 & 1024u) == 0) { lu = sm; lv = big; } else { lu = big; lv = sm; }
                rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
                uint r4 = (uint)((rs * 2685821657736338717UL) >> 32);
                if (n >= 4 && (r4 ^ (r0 << 3)) < bigThr)
                {   // segment exchange: both blocks long (3 edges change, orientation preserved)
                    rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
                    uint r5 = (uint)((rs * 2685821657736338717UL) >> 32);
                    lu = logDist[(int)(r5 & (LD - 1))]; lv = logDist[(int)((r5 >> 10) & (LD - 1))];
                    if (lu > n - 1) lu = n - 1;
                    if (lu + lv > n) lv = n - lu;
                    rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
                    r4 = (uint)((rs * 2685821657736338717UL) >> 32);
                }
                a = (int)(((ulong)r4 * (ulong)(n - lu - lv + 1)) >> 32);
                c = a + lu + lv - 1;
                int mid = a + lu;
                long soU = PO[mid] - PO[a], spU = PP[mid] - PP[a];
                long soV = PO[c + 1] - PO[mid], spV = PP[c + 1] - PP[mid];
                dC = soV * spU - soU * spV;
                if (costOnly) { dG = 0; dE = 0; }
                else
                {
                    int p = a > 0 ? perm[a - 1] : n, r = c < n - 1 ? perm[c + 1] : n;
                    int u1 = perm[a], ul = perm[mid - 1], v1 = perm[mid], vl = perm[c];
                    long D = -SR[p * n1 + u1] - SR[ul * n1 + v1] - SR[vl * n1 + r]
                             + SR[p * n1 + v1] + SR[vl * n1 + u1] + SR[ul * n1 + r];
                    dE = ((D + 8388608L) & 16777215L) - 8388608L; dG = (D - dE) >> 24;
                }
            }

            // ---- objective change ----
            long nC = C + dC;
            double dJ;
            if (costOnly) dJ = -(double)dC * invB;
            else
            {
                double x = (double)dG * invQG, lg;
                if (x > -0.02 && x < 0.02) lg = x * (1.0 - x * (0.5 - x * (0.3333333333333333 - x * 0.25)));
                else lg = Math.Log(1.0 + x);
                dJ = lg - (double)dC * invB - 2e-6 * (double)dE;
            }
            double penOld = C > Bl ? (double)(C - Bl) * invB : 0.0;
            double penNew = nC > Bl ? (double)(nC - Bl) * invB : 0.0;
            dJ -= lam * (penNew - penOld);

            if (dJ < 0.0)
            {
                if (dJ < -18.0 * T) continue;
                rs ^= rs >> 12; rs ^= rs << 25; rs ^= rs >> 27;
                double u = ((double)(uint)((rs * 2685821657736338717UL) >> 32) + 0.5) * invU32;
                if (dJ <= T * Math.Log(u)) continue;
            }

            // ---- feasibility (windows + precedence), only for moves that pass Metropolis ----
            if (isSwap)
            {
                int pa = perm[i], pb = perm[j];
                if (lo[pb] > i || hi[pb] < i || lo[pa] > j || hi[pa] < j) continue;
                bool bad = false;
                for (int e = sStart[pa]; e < sStart[pa + 1]; e++) if (pos[sList[e]] <= j) { bad = true; break; }
                if (bad) continue;
                for (int e = pStart[pb]; e < pStart[pb + 1]; e++) if (pos[pList[e]] >= i) { bad = true; break; }
                if (bad) continue;
                // apply
                perm[i] = pb; perm[j] = pa; pos[pb] = i; pos[pa] = j;
                long dO = O[pb] - O[pa], dP = Pin[pb] - Pin[pa];
                for (int k = i + 1; k <= j; k++) { PO[k] += dO; PP[k] += dP; }
            }
            else
            {
                int mid = a + lu;
                for (int k = mid; k <= c; k++) { if (lo[perm[k]] > k - lu) goto reject; }
                for (int k = a; k < mid; k++) { if (hi[perm[k]] < k + lv) goto reject; }
                if (lu <= lv)
                {
                    for (int k = a; k < mid; k++)
                    {
                        int u = perm[k];
                        for (int e = sStart[u]; e < sStart[u + 1]; e++) { int q = pos[sList[e]]; if (q >= mid && q <= c) goto reject; }
                    }
                }
                else
                {
                    for (int k = mid; k <= c; k++)
                    {
                        int v = perm[k];
                        for (int e = pStart[v]; e < pStart[v + 1]; e++) { int q = pos[pList[e]]; if (q >= a && q < mid) goto reject; }
                    }
                }
                // apply: V then U
                Array.Copy(perm, a, tmp, 0, lu + lv);
                Array.Copy(tmp, lu, perm, a, lv);
                Array.Copy(tmp, 0, perm, a + lv, lu);
                for (int k = a; k <= c; k++) pos[perm[k]] = k;
                for (int k = a; k < c; k++) { int x = perm[k]; PO[k + 1] = PO[k] + O[x]; PP[k + 1] = PP[k] + Pin[x]; }
            }
            G += dG; E += dE; C = nC; acc++;
            if (dG != 0) invQG = 1.0 / (double)(Q0 + G + 1);
            if (C <= Bl)
            {
                double tj = Math.Log((double)(Q0 + G + 1)) - (double)C * invB - 2e-6 * (double)E;
                if (tj > bestTrue) { bestTrue = tj; Array.Copy(perm, bestPerm, n); haveBest = true; }
            }
            continue;
        reject:;
        }
        curG = G; curE = E; curC = C; rngState = rs; moves += mv; accepted += acc;
    }

    // ---------------- main ----------------
    public static void Main(string[] args)
    {
        long t0 = Stopwatch.GetTimestamp();
        double tpm = Stopwatch.Frequency / 1000.0;
        if (args.Length > 0) TIME_MS = double.Parse(args[0], CultureInfo.InvariantCulture);
        if (args.Length > 1) T0F = double.Parse(args[1], CultureInfo.InvariantCulture);
        if (args.Length > 2) T1F = double.Parse(args[2], CultureInfo.InvariantCulture);
        if (args.Length > 3) LAM0 = double.Parse(args[3], CultureInfo.InvariantCulture);
        if (args.Length > 4) LAM1 = double.Parse(args[4], CultureInfo.InvariantCulture);
        if (args.Length > 5) P_SWAP = double.Parse(args[5], CultureInfo.InvariantCulture);
        if (args.Length > 6) VERBOSE = args[6] == "v";
        if (args.Length > 7) rngState ^= (ulong)long.Parse(args[7]) * 0x9E3779B97F4A7C15UL;
        if (args.Length > 8) P_BIG = double.Parse(args[8], CultureInfo.InvariantCulture);

        ReadInput();
        if (N == 1) { Console.Out.Write("1\n"); return; }

        perm = new int[N]; pos = new int[N]; bestPerm = new int[N]; tmp = new int[N + 4];
        PO = new long[N + 1]; PP = new long[N + 1];
        logDist = new int[LD];
        for (int k = 0; k < LD; k++)
        {
            int v = (int)Math.Exp((k + 0.5) / LD * Math.Log(N));
            if (v < 1) v = 1; if (v > N) v = N; logDist[k] = v;
        }

        int[] init = Construct();
        if (init == null) { init = new int[N]; for (int i = 0; i < N; i++) init[i] = i; }
        InitState(init);
        int[] initCopy = (int[])init.Clone();

        double budgetMs = Math.Min(TIME_MS, 50.0 + 0.04 * N * (double)N);   // small inputs saturate quickly
        long endAll = t0 + (long)(budgetMs * tpm);
        if (curC <= B)
        {
            bestTrue = Math.Log((double)(Qtot + curG + 1)) - (double)curC / B - 2e-6 * curE;
            Array.Copy(perm, bestPerm, N); haveBest = true;
        }
        double tAfterInit = (Stopwatch.GetTimestamp() - t0) / tpm;

        // ---- phase 1: make the budget hold (cost-only annealing, hot -> cold, retried if needed) ----
        if (curC > B)
        {
            double sc = SampleScale(true);
            for (int attempt = 0; attempt < 4 && curC > B; attempt++)
            {
                long now = Stopwatch.GetTimestamp();
                if (now >= endAll) break;
                long win = (long)((endAll - now) * (attempt == 0 ? 0.40 : 0.50));
                Anneal(now, now + win, 0.3 * sc, 0.001 * sc, 0.0, 0.0, true, true);
                if (VERBOSE) Console.Error.WriteLine("phase1 attempt " + attempt + " cost/B=" + ((double)curC / B).ToString("F5") + " feasible=" + (curC <= B));
            }
            InitState(perm);                      // G,E were not tracked in cost-only mode
            haveBest = false; bestTrue = double.NegativeInfinity;
            if (curC <= B)
            {
                bestTrue = Math.Log((double)(Qtot + curG + 1)) - (double)curC / B - 2e-6 * curE;
                Array.Copy(perm, bestPerm, N); haveBest = true;
            }
        }

        // ---- phase 2: main annealing on ln(score) ----
        {
            double sc = SampleScale(false);
            long now = Stopwatch.GetTimestamp();
            long mainEnd = now + (long)((endAll - now) * (1.0 - POLISH));
            if (mainEnd > now)
                Anneal(now, mainEnd, T0F * sc, T1F * sc, LAM0, LAM1, false, false);
            // polish: restart from best and cool further
            if (haveBest)
            {
                InitState((int[])bestPerm.Clone());
                now = Stopwatch.GetTimestamp();
                if (endAll > now) Anneal(now, endAll, T1F * sc * 0.6, T1F * sc * 0.03, LAM1, LAM1, false, false);
            }
        }

        if (VERBOSE)
        {
            long g0 = curG, e0 = curE, c0 = curC;
            InitState(perm);
            Console.Error.WriteLine("delta-check: " + (g0 == curG && e0 == curE && c0 == curC ? "OK" : "MISMATCH " + g0 + "/" + curG + " " + e0 + "/" + curE + " " + c0 + "/" + curC));
        }
        int[] ans = haveBest ? bestPerm : perm;
        long cost;
        if (!Verify(ans, out cost))
        {
            if (Verify(initCopy, out cost)) ans = initCopy;   // never print something worse than the verified start
            else if (!haveBest) ans = perm;
        }
        if (VERBOSE)
        {
            long c2; bool ok = Verify(ans, out c2);
            long gg = 0, ee = 0;
            for (int k = 0; k + 1 < N; k++) { gg += Sm[ans[k] * N + ans[k + 1]]; ee += Rm[ans[k] * N + ans[k + 1]]; }
            double Uu = (Qtot + 100000.0 * (N - 1)) / 1000.0;
            double sc = 100.0 * ((Qtot + gg) / 1000.0) / Uu * Math.Exp(-(double)c2 / B) * Math.Exp(-0.002 * ee / 1000.0);
            Console.Error.WriteLine("SCORE=" + sc.ToString("F6"));
            Console.Error.WriteLine("moves=" + moves + " acc=" + accepted + " valid=" + ok + " cost/B=" + ((double)c2 / B).ToString("F4")
                + " time=" + ((Stopwatch.GetTimestamp() - t0) / tpm).ToString("F0") + "ms initDone=" + tAfterInit.ToString("F0") + "ms");
        }
        StringBuilder sb = new StringBuilder(N * 4);
        for (int k = 0; k < N; k++) { if (k > 0) sb.Append(' '); sb.Append(ans[k] + 1); }
        sb.Append('\n');
        Console.Out.Write(sb.ToString());
        Console.Out.Flush();
    }
}