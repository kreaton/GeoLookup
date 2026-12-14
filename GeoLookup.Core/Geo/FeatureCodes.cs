namespace GeoLookup.Geo;

/// <summary>Short English names for the GeoNames feature codes common in the Danish data.</summary>
public static class FeatureCodes
{
    private static readonly Dictionary<string, string> Codes = new(StringComparer.Ordinal)
    {
        ["PPL"] = "populated place", ["PPLA"] = "regional seat", ["PPLA2"] = "municipal seat",
        ["PPLC"] = "capital", ["PPLL"] = "locality", ["PPLX"] = "section of town",
        ["PPLH"] = "historical place", ["PPLF"] = "farm village", ["PPLQ"] = "abandoned place",
        ["PPLS"] = "populated places", ["PPLW"] = "destroyed place",
        ["ADM1"] = "region", ["ADM2"] = "municipality", ["PCLI"] = "country",
        ["FRM"] = "farm", ["EST"] = "estate", ["HTL"] = "hotel", ["CH"] = "church",
        ["RSTN"] = "railway station", ["CSTL"] = "castle", ["MUS"] = "museum", ["SCH"] = "school",
        ["AIRP"] = "airport", ["AIRF"] = "airfield", ["PRT"] = "port", ["HSP"] = "hospital",
        ["FRST"] = "forest", ["PRK"] = "park", ["HLL"] = "hill", ["ISL"] = "island", ["ISLS"] = "islands",
        ["PT"] = "point", ["BCH"] = "beach", ["CAPE"] = "cape", ["PEN"] = "peninsula",
        ["SHOL"] = "shoal", ["STM"] = "stream", ["HBR"] = "harbor", ["LK"] = "lake",
        ["BAY"] = "bay", ["CHNM"] = "marine channel", ["FJD"] = "fjord", ["SD"] = "sound",
        ["MILL"] = "mill", ["LTHSE"] = "lighthouse", ["BDG"] = "bridge", ["MAR"] = "marina",
    };

    private static readonly Dictionary<string, string> Classes = new(StringComparer.Ordinal)
    {
        ["A"] = "administrative area", ["H"] = "water", ["L"] = "area", ["P"] = "populated place",
        ["R"] = "road / railroad", ["S"] = "spot / building", ["T"] = "terrain",
        ["U"] = "undersea", ["V"] = "vegetation",
    };

    public static string Describe(string featureClass, string featureCode) =>
        Codes.TryGetValue(featureCode, out var d) ? d
        : Classes.TryGetValue(featureClass, out var c) ? $"{c} ({featureCode})"
        : featureCode;
}
