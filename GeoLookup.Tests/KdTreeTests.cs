using GeoLookup.Geo;

namespace GeoLookup.Tests;

public class KdTreeTests
{
    private static Vec3[] RandomPoints(int n, Random rng) =>
        Enumerable.Range(0, n).Select(_ => SphereMath.ToUnitVector(rng.NextDouble() * 180 - 90, rng.NextDouble() * 360 - 180)).ToArray();

    private static double Dist2(Vec3 a, Vec3 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z);

    [Fact]
    public void NearestMatchesBruteForce()
    {
        var rng = new Random(42);
        var points = RandomPoints(20_000, rng);
        var tree = new KdTree3D(points);
        foreach (var q in RandomPoints(300, rng))
        {
            var expected = Enumerable.Range(0, points.Length).OrderBy(i => Dist2(points[i], q)).Take(5).ToArray();
            var actual = tree.Nearest(q, 5).Select(r => r.Id).ToArray();
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void FilterIsApplied()
    {
        var rng = new Random(7);
        var points = RandomPoints(5_000, rng);
        var tree = new KdTree3D(points);
        var q = SphereMath.ToUnitVector(10, 10);
        var expected = Enumerable.Range(0, points.Length).Where(i => i % 3 == 0).OrderBy(i => Dist2(points[i], q)).Take(3).ToArray();
        Assert.Equal(expected, tree.Nearest(q, 3, i => i % 3 == 0).Select(r => r.Id).ToArray());
    }

    [Fact]
    public void ExportAndReimportGiveTheSameAnswers()
    {
        var rng = new Random(3);
        var points = RandomPoints(2_000, rng);
        var tree = new KdTree3D(points);
        var (coords, ids, axis) = tree.Export();
        var copy = new KdTree3D(coords, ids, axis);
        foreach (var q in RandomPoints(50, rng))
            Assert.Equal(tree.Nearest(q, 3).Select(r => r.Id), copy.Nearest(q, 3).Select(r => r.Id));
    }
}
