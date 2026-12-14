namespace GeoLookup.Geo;

/// <summary>
/// A static, balanced k-d tree over points in 3D Cartesian space.
/// Points are stored as unit-sphere vectors (see <see cref="SphereMath"/>), so the
/// Euclidean (chord) distance is monotonic with great-circle distance and the
/// nearest neighbours in 3D are exactly the nearest neighbours on the globe.
/// The tree is implicit: the node for a range [lo, hi) is the element at mid = (lo+hi)/2,
/// so no node objects are allocated.
/// </summary>
public sealed class KdTree3D
{
    private readonly double[] _coords;   // x,y,z per tree slot (tree order)
    private readonly int[] _ids;         // original item index per tree slot
    private readonly byte[] _axis;       // split axis per tree slot

    public int Count => _ids.Length;

    /// <summary>Number of nodes examined by the most recent query (for diagnostics).</summary>
    public int LastVisited { get; private set; }

    public KdTree3D(IReadOnlyList<Vec3> points)
    {
        int n = points.Count;
        _coords = new double[n * 3];
        _ids = new int[n];
        _axis = new byte[n];
        for (int i = 0; i < n; i++)
        {
            _ids[i] = i;
            _coords[i * 3] = points[i].X;
            _coords[i * 3 + 1] = points[i].Y;
            _coords[i * 3 + 2] = points[i].Z;
        }
        Build(0, n);
    }

    /// <summary>Recreates a tree from arrays produced by <see cref="Export"/> (used by the index cache).</summary>
    internal KdTree3D(double[] coords, int[] ids, byte[] axis)
    {
        if (coords.Length != ids.Length * 3 || axis.Length != ids.Length)
            throw new ArgumentException("Inconsistent k-d tree arrays.");
        _coords = coords; _ids = ids; _axis = axis;
    }

    internal (double[] Coords, int[] Ids, byte[] Axis) Export() => (_coords, _ids, _axis);

    private void Build(int lo, int hi)
    {
        if (hi - lo <= 1)
        {
            if (hi - lo == 1) _axis[lo] = 0;
            return;
        }

        // Split on the axis with the largest spread: better than round-robin for data that
        // occupies a small cap of the sphere (e.g. one country).
        int axis = WidestAxis(lo, hi);
        int mid = (lo + hi) >> 1;
        Select(lo, hi - 1, mid, axis);
        _axis[mid] = (byte)axis;
        Build(lo, mid);
        Build(mid + 1, hi);
    }

    private int WidestAxis(int lo, int hi)
    {
        Span<double> min = [double.MaxValue, double.MaxValue, double.MaxValue];
        Span<double> max = [double.MinValue, double.MinValue, double.MinValue];
        for (int i = lo; i < hi; i++)
        {
            for (int a = 0; a < 3; a++)
            {
                double v = _coords[i * 3 + a];
                if (v < min[a]) min[a] = v;
                if (v > max[a]) max[a] = v;
            }
        }
        int best = 0;
        for (int a = 1; a < 3; a++)
            if (max[a] - min[a] > max[best] - min[best]) best = a;
        return best;
    }

    /// <summary>Quickselect (Hoare partition) so that slot k holds the k-th smallest on the axis.</summary>
    private void Select(int left, int right, int k, int axis)
    {
        while (right > left)
        {
            double pivot = _coords[((left + right) >> 1) * 3 + axis];
            int i = left, j = right;
            while (i <= j)
            {
                while (_coords[i * 3 + axis] < pivot) i++;
                while (_coords[j * 3 + axis] > pivot) j--;
                if (i <= j) { Swap(i, j); i++; j--; }
            }
            if (k <= j) right = j;
            else if (k >= i) left = i;
            else return;
        }
    }

    private void Swap(int a, int b)
    {
        (_ids[a], _ids[b]) = (_ids[b], _ids[a]);
        int ia = a * 3, ib = b * 3;
        (_coords[ia], _coords[ib]) = (_coords[ib], _coords[ia]);
        (_coords[ia + 1], _coords[ib + 1]) = (_coords[ib + 1], _coords[ia + 1]);
        (_coords[ia + 2], _coords[ib + 2]) = (_coords[ib + 2], _coords[ia + 2]);
    }

    /// <summary>
    /// Returns up to <paramref name="k"/> nearest items, closest first, as
    /// (original index, squared chord distance). Items rejected by <paramref name="filter"/> are skipped.
    /// </summary>
    public List<(int Id, double ChordSq)> Nearest(Vec3 q, int k, Func<int, bool>? filter = null)
    {
        var best = new BoundedMaxList(Math.Max(1, k));
        LastVisited = 0;
        Search(0, _ids.Length, q, best, filter);
        return best.ToSortedList();
    }

    private void Search(int lo, int hi, Vec3 q, BoundedMaxList best, Func<int, bool>? filter)
    {
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            LastVisited++;
            int o = mid * 3;
            double dx = _coords[o] - q.X, dy = _coords[o + 1] - q.Y, dz = _coords[o + 2] - q.Z;
            double d2 = dx * dx + dy * dy + dz * dz;
            int id = _ids[mid];
            if (d2 < best.Worst && (filter is null || filter(id)))
                best.Add(id, d2);

            if (hi - lo == 1) return;

            int axis = _axis[mid];
            double diff = q[axis] - _coords[o + axis];
            int nearLo, nearHi, farLo, farHi;
            if (diff < 0) { nearLo = lo; nearHi = mid; farLo = mid + 1; farHi = hi; }
            else { nearLo = mid + 1; nearHi = hi; farLo = lo; farHi = mid; }

            Search(nearLo, nearHi, q, best, filter);

            // Only cross the splitting plane if a closer point could exist on the other side.
            if (diff * diff >= best.Worst) return;
            lo = farLo; hi = farHi; // tail-iterate into the far side
        }
    }

    /// <summary>Keeps the k smallest distances; small k so a sorted array is fastest.</summary>
    private sealed class BoundedMaxList(int capacity)
    {
        private readonly int[] _ids = new int[capacity];
        private readonly double[] _d = new double[capacity];
        private int _count;

        public double Worst => _count < capacity ? double.PositiveInfinity : _d[_count - 1];

        public void Add(int id, double d2)
        {
            int i = _count < capacity ? _count++ : capacity - 1;
            while (i > 0 && _d[i - 1] > d2)
            {
                _d[i] = _d[i - 1];
                _ids[i] = _ids[i - 1];
                i--;
            }
            _d[i] = d2;
            _ids[i] = id;
        }

        public List<(int, double)> ToSortedList()
        {
            var list = new List<(int, double)>(_count);
            for (int i = 0; i < _count; i++) list.Add((_ids[i], _d[i]));
            return list;
        }
    }
}
