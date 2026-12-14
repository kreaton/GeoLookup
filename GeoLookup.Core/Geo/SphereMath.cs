namespace GeoLookup.Geo;

public readonly record struct Vec3(double X, double Y, double Z)
{
    public double this[int axis] => axis switch { 0 => X, 1 => Y, _ => Z };
}

public static class SphereMath
{
    /// <summary>Mean Earth radius (IUGG), km.</summary>
    public const double EarthRadiusKm = 6371.0088;

    /// <summary>(lat, lon) in degrees → point on the unit sphere.</summary>
    public static Vec3 ToUnitVector(double latDeg, double lonDeg)
    {
        double lat = latDeg * Math.PI / 180.0, lon = lonDeg * Math.PI / 180.0;
        double cosLat = Math.Cos(lat);
        return new Vec3(cosLat * Math.Cos(lon), cosLat * Math.Sin(lon), Math.Sin(lat));
    }

    /// <summary>Squared chord length between unit vectors → great-circle distance in km.</summary>
    public static double ChordSqToKm(double chordSq)
    {
        double chord = Math.Sqrt(chordSq);
        return 2.0 * Math.Asin(Math.Min(1.0, chord / 2.0)) * EarthRadiusKm;
    }

    /// <summary>Initial bearing from point 1 to point 2, degrees 0..360.</summary>
    public static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double φ1 = lat1 * Math.PI / 180, φ2 = lat2 * Math.PI / 180, Δλ = (lon2 - lon1) * Math.PI / 180;
        double y = Math.Sin(Δλ) * Math.Cos(φ2);
        double x = Math.Cos(φ1) * Math.Sin(φ2) - Math.Sin(φ1) * Math.Cos(φ2) * Math.Cos(Δλ);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    public static string Compass(double bearing)
    {
        string[] dirs = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        return dirs[(int)Math.Round(bearing / 45.0) % 8];
    }
}
