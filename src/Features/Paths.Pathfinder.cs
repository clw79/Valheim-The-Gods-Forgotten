using System.Collections.Generic;
using UnityEngine;

namespace TheGodsForgotten
{
    internal static partial class Paths
    {
        // Finds a path over land between two points, on a grid of 8 m squares.
        //
        // This is the classic "A*" search: it grows outwards from the start, always trying the square
        // that looks cheapest so far plus the straight distance still to go, until it reaches the goal.
        // A step costs its length, more when it climbs or drops (SlopeCost), much more when it is very
        // steep, less along a path we already planned (PathReuse), so paths join up. Water (sea, lakes,
        // rivers) can't be crossed. Land heights come from WorldGenerator.GetHeight, the same maths the
        // game uses to build the ground, so we can plan paths before the land exists.
        private sealed class Pathfinder
        {
            internal const float Cell = 8f;
            private const float SteepGrade = 0.7f;      // a rise of 0.7 m per metre counts as a cliff
            private const float SteepPenalty = 30f;

            private readonly WorldGenerator _gen;
            private readonly float _water;
            private readonly Dictionary<long, float> _heights = new Dictionary<long, float>();

            // Squares a path already passes through (filled in by Network as paths are planned).
            internal readonly HashSet<long> TrailCells = new HashSet<long>();

            internal Pathfinder(WorldGenerator gen, float waterLevel)
            {
                _gen = gen;
                _water = waterLevel;
            }

            internal static long Key(int x, int z) { return ((long)x << 32) ^ (uint)z; }
            internal static int CellOf(float v) { return Mathf.RoundToInt(v / Cell); }

            internal float Height(int x, int z)
            {
                long k = Key(x, z);
                float h;
                if (!_heights.TryGetValue(k, out h))
                {
                    h = _gen.GetHeight(x * Cell, z * Cell);
                    _heights[k] = h;
                }
                return h;
            }

            // Ground at least half a metre above the water line.
            internal bool IsLand(int x, int z) { return Height(x, z) > _water + 0.5f; }

            private static readonly int[] DX = { 1, -1, 0, 0, 1, 1, -1, -1 };
            private static readonly int[] DZ = { 0, 0, 1, -1, 1, -1, 1, -1 };
            private static readonly float[] Len = { 1f, 1f, 1f, 1f, 1.4142f, 1.4142f, 1.4142f, 1.4142f };

            // The path from a to b as world points 8 m apart, or null if none was found within
            // SearchLimit squares. Squares within startFree/endFree metres of the ends may be wet
            // (harbours and other locations that sit at the water's edge).
            internal List<Vector2> Find(Vector2 a, Vector2 b, float startFree, float endFree, int limit)
            {
                int sx = CellOf(a.x), sz = CellOf(a.y), gx = CellOf(b.x), gz = CellOf(b.y);
                float startFree2 = (startFree / Cell) * (startFree / Cell);
                float endFree2 = (endFree / Cell) * (endFree / Cell);
                float reuse = PathReuse.Value;
                float slope = SlopeCost.Value;

                var open = new Heap();
                var cost = new Dictionary<long, float>();
                var from = new Dictionary<long, long>();
                var done = new HashSet<long>();
                long start = Key(sx, sz), goal = Key(gx, gz);
                cost[start] = 0f;
                open.Push(start, Dist(sx, sz, gx, gz));
                int tried = 0;

                while (open.Count > 0)
                {
                    long cur = open.Pop();
                    if (!done.Add(cur)) continue;   // already handled at a lower cost
                    int cx = (int)(cur >> 32), cz = (int)(uint)cur;
                    if (cur == goal) return Trace(from, cur);
                    if (++tried > limit) return null;
                    float curCost = cost[cur];
                    float curH = Height(cx, cz);

                    for (int d = 0; d < 8; d++)
                    {
                        int nx = cx + DX[d], nz = cz + DZ[d];
                        long nk = Key(nx, nz);
                        float nh = Height(nx, nz);
                        if (nh <= _water + 0.5f)
                        {
                            float ds = (nx - sx) * (nx - sx) + (nz - sz) * (nz - sz);
                            float dg = (nx - gx) * (nx - gx) + (nz - gz) * (nz - gz);
                            if (ds > startFree2 && dg > endFree2) continue;
                        }
                        float stepLen = Len[d] * Cell;
                        float grade = Mathf.Abs(nh - curH) / stepLen;
                        float step = stepLen * (1f + slope * grade * grade * 4f);
                        if (grade > SteepGrade) step *= SteepPenalty;
                        if (TrailCells.Contains(nk)) step *= reuse;
                        float c = curCost + step;
                        float old;
                        if (cost.TryGetValue(nk, out old) && old <= c) continue;
                        cost[nk] = c;
                        from[nk] = cur;
                        // Cost so far plus the straight distance still to go keeps the search heading
                        // for the goal instead of spreading out in every direction.
                        open.Push(nk, c + Dist(nx, nz, gx, gz) * Cell);
                    }
                }
                return null;
            }

            private static float Dist(int ax, int az, int bx, int bz)
            {
                float dx = ax - bx, dz = az - bz;
                return Mathf.Sqrt(dx * dx + dz * dz);
            }

            private static List<Vector2> Trace(Dictionary<long, long> from, long end)
            {
                var path = new List<Vector2>();
                long k = end;
                while (true)
                {
                    path.Add(new Vector2((int)(k >> 32) * Cell, (int)(uint)k * Cell));
                    long prev;
                    if (!from.TryGetValue(k, out prev)) break;
                    k = prev;
                }
                path.Reverse();
                return path;
            }

            // A small "cheapest first" queue (binary heap) of grid squares.
            private sealed class Heap
            {
                private readonly List<long> _keys = new List<long>();
                private readonly List<float> _pri = new List<float>();
                internal int Count { get { return _keys.Count; } }

                internal void Push(long key, float pri)
                {
                    _keys.Add(key); _pri.Add(pri);
                    int i = _keys.Count - 1;
                    while (i > 0)
                    {
                        int p = (i - 1) / 2;
                        if (_pri[p] <= _pri[i]) break;
                        Swap(i, p); i = p;
                    }
                }

                internal long Pop()
                {
                    long top = _keys[0];
                    int last = _keys.Count - 1;
                    _keys[0] = _keys[last]; _pri[0] = _pri[last];
                    _keys.RemoveAt(last); _pri.RemoveAt(last);
                    int i = 0, n = _keys.Count;
                    while (true)
                    {
                        int l = i * 2 + 1, r = l + 1, m = i;
                        if (l < n && _pri[l] < _pri[m]) m = l;
                        if (r < n && _pri[r] < _pri[m]) m = r;
                        if (m == i) break;
                        Swap(i, m); i = m;
                    }
                    return top;
                }

                private void Swap(int a, int b)
                {
                    long k = _keys[a]; _keys[a] = _keys[b]; _keys[b] = k;
                    float p = _pri[a]; _pri[a] = _pri[b]; _pri[b] = p;
                }
            }
        }
    }
}
