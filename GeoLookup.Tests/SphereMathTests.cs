using GeoLookup.Geo;

namespace GeoLookup.Tests;

public class SphereMathTests
{
    [Fact]
    public void UnitVectorsHaveLengthOne()
    {
        foreach (var (lat, lon) in new[] { (0.0, 0.0), (90.0, 0.0), (-45.5, 170.2), (55.7, 12.6) })
        {
            var v = SphereMath.ToUnitVector(lat, lon);
            Assert.Equal(1.0, Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z), 12);
        }
    }

    [Fact]
    public void CopenhagenToAarhusIsAbout157Km()
    {
        var a = SphereMath.ToUnitVector(55.67594, 12.56553);
        var b = SphereMath.ToUnitVector(56.15674, 10.21076);
        double chordSq = Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2);
        Assert.InRange(SphereMath.ChordSqToKm(chordSq), 155, 159);
    }

    [Fact]
    public void AntipodesAreHalfTheEarthApart()
    {
        Assert.Equal(Math.PI * 6371.0088, SphereMath.ChordSqToKm(4.0), 3);
    }
}
