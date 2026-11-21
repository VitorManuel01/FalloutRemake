using System;

namespace FalloutRemake.Geometry;

/// <summary>
/// Pure .NET spatial blueprint for the Arroyo Great Bridge canyon (<c>maps/arbridge.map</c>, Map 5):
/// exact North &amp; South canyon rim contours derived from Fallout 2's original blockers, multi-terraced
/// 14.2m-deep 3D gorge relief with four bold protruding sunlit rocky-earth cliff shelves (West mid-cliff
/// ledge, East Saguaro ledge, stepped-up East Barrel Cactus ledge, and Far-East ledge), canonical bridge
/// span coordinates, and exact canonical camera-ray surface intersection grounding every cliff cactus,
/// bush, tree, and the ravine skeleton 0.000m flush onto the sculpted 3D surface with zero screen drift.
/// </summary>
public static class ArroyoBridgeCanyon
{
    /// <summary>Canonical Fallout 2 camera pitch tangent (<c>tan(atan(0.4804))</c>).</summary>
    public const double CameraPitchTan = 0.4804;

    /// <summary>1 / tan(pitch): horizontal meters shifted screen-North per -1m elevation along the camera ray.</summary>
    public const double RayNorthPerMeterDown = 1.0 / CameraPitchTan;

    /// <summary>Original screen-Y pixels shifted per 1.0m of vertical elevation change at canonical pitch.</summary>
    public static readonly double ScreenYPerMeterY =
        Math.Cos(Math.Atan(CameraPitchTan)) * MapScrollBounds.PixelsPerOrthoUnit; // ~28.8442 px/m

    /// <summary>Unit vector pointing pure screen-North (-sy, Δsx = 0) in Fallout world (X, Z) space.</summary>
    public const double ScreenNorthX = 0.5;
    public const double ScreenNorthZ = -0.8660254037844386;

    /// <summary>Unit vector pointing pure screen-East (+sx, Δsy = 0) in Fallout world (X, Z) space.</summary>
    public const double ScreenEastX = 0.8660254037844386;
    public const double ScreenEastZ = 0.5;

    /// <summary>Exact horizontal centerline X of the walkable bridge corridor (between col 107 railing 79.75 and col 104 blocker 82.34).</summary>
    public const double BridgeCenterAbsX = 81.05;

    /// <summary>Exact North-to-South midpoint Z of the bridge span (absZ 99.10 .. 125.00).</summary>
    public const double BridgeCenterAbsZ = 112.05;

    /// <summary>Exact calibrated bridge span length in meters matching <c>arail00..25.frm</c> and both rim landings.</summary>
    public const float BridgeLengthMeters = 25.90f;

    /// <summary>Exact outer railing-to-railing width in meters fitting cleanly between col 107 and col 104.</summary>
    public const float BridgeWidthMeters = 2.60f;

    /// <summary>Maximum abyssal gorge depth (meters below Y=0) directly beneath the suspension bridge.</summary>
    public const float AbyssDepth = -14.2f;

    /// <summary>West mid-cliff protruding rock shelf elevation (meters) hosting barrel cactus, bush and small dead tree.</summary>
    public const float WestLedgeDepth = -3.05f;

    /// <summary>East mid-cliff Saguaro &amp; bush protruding terrace elevation (meters).</summary>
    public const float EastSaguaroLedgeDepth = -6.50f;

    /// <summary>East stepped-up Barrel Cactus protruding terrace elevation (meters).</summary>
    public const float EastBarrelLedgeDepth = -5.25f;

    /// <summary>Far-East protruding rocky terrace elevation (meters) east of the vertical slot crevice.</summary>
    public const float FarEastLedgeDepth = -5.30f;

    /// <summary>Shadowed rocky ravine floor shelf elevation (meters) for the skeleton beneath the bridge.</summary>
    public const float RavineSkeletonDepth = -11.80f;

    /// <summary>North canyon rim lip in Fallout 2 OriginalScreen Y pixels as a function of OriginalScreen X.</summary>
    public static double NorthRimScreenY(double sx)
    {
        double baseY;
        if (sx <= 3810.0) baseY = 704.0;
        else if (sx <= 3868.0) baseY = LerpSmooth(704.0, 666.0, (sx - 3810.0) / 58.0);
        else if (sx <= 3922.0) baseY = LerpSmooth(666.0, 604.0, (sx - 3868.0) / 54.0);
        else if (sx <= 4060.0) baseY = LerpSmooth(604.0, 598.0, (sx - 3922.0) / 138.0);
        else if (sx <= 4440.0) baseY = LerpSmooth(598.0, 602.0, (sx - 4060.0) / 380.0);
        else if (sx <= 4680.0) baseY = LerpSmooth(602.0, 616.0, (sx - 4440.0) / 240.0);
        else baseY = 616.0;

        double jitter = Math.Sin(sx * 0.023 + 0.7) * 5.0 + Math.Sin(sx * 0.067 + 2.1) * 2.8;
        double abutmentGuard = SmoothStep(3830.0, 3855.0, sx) * (1.0 - SmoothStep(3895.0, 3925.0, sx));
        return baseY + jitter * (1.0 - abutmentGuard);
    }

    /// <summary>South canyon rim lip in Fallout 2 OriginalScreen Y pixels as a function of OriginalScreen X.</summary>
    public static double SouthRimScreenY(double sx)
    {
        double baseY;
        if (sx <= 3995.0) baseY = 1034.0;
        else if (sx <= 4115.0) baseY = LerpSmooth(1034.0, 1018.0, (sx - 3995.0) / 120.0);
        else if (sx <= 4245.0) baseY = LerpSmooth(1018.0, 956.0, (sx - 4115.0) / 130.0);
        else if (sx <= 4360.0) baseY = LerpSmooth(956.0, 948.0, (sx - 4245.0) / 115.0);
        else baseY = 948.0;

        double jitter = Math.Sin(sx * 0.021 + 1.4) * 4.5 + Math.Cos(sx * 0.059 - 0.8) * 2.5;
        double abutmentGuard = SmoothStep(4215.0, 4245.0, sx) * (1.0 - SmoothStep(4295.0, 4330.0, sx));
        return baseY + jitter * (1.0 - abutmentGuard);
    }

    /// <summary>True when a Fallout 2 OriginalScreen coordinate lies strictly inside the Map 5 canyon gorge band.</summary>
    public static bool IsInsideCanyonBand(double sx, double sy, double rimMarginPx = 0.0)
    {
        double ny = NorthRimScreenY(sx) + rimMarginPx;
        double syRim = SouthRimScreenY(sx) - rimMarginPx;
        return sy > ny && sy < syRim;
    }

    /// <summary>
    /// Evaluates the protruding horizontal ledge lip (in screen-Y pixels south of NorthRim) and shelf elevation
    /// for the 4 sculpted rocky-earth terraces along the North cliff wall.
    /// Returns (ledgeMask in 0..1, shelfTopY, shelfStartDn, shelfLipDn).
    /// </summary>
    public static (double LedgeWeight, double ShelfY, double StartDn, double LipDn) SampleNorthLedgeProfile(double sx)
    {
        // 1) West Mid-Cliff Protruding Shelf (sx <= 3695): Barrel Cactus (3536,824), Bush (3600,824), Tree (3632,824)
        //    Back crease lands at sy≈804, front overhanging lip at sy≈846 — all 3 props hit dead-center (dn≈32)!
        double westW = 1.0 - SmoothStep(3668.0, 3704.0, sx);
        double westLip = 54.0 + Math.Sin(sx * 0.048 + 0.5) * 4.5 + Math.Cos(sx * 0.11) * 2.0;

        // 2) East Saguaro & Green Bush Shelf (sx 4125..4365): Bush (4240,824), Tall Saguaro (4272,824)
        //    Slopes gently upward from -6.90m (beside bridge) to -6.15m (meeting the Barrel Cactus step)!
        double eastSaguaroW = SmoothStep(4116.0, 4152.0, sx) * (1.0 - SmoothStep(4352.0, 4378.0, sx));
        double saguaroTilt = Math.Clamp((sx - 4140.0) / 215.0, 0.0, 1.0);
        double eastSaguaroY = -6.90 + 0.75 * saguaroTilt;
        double eastSaguaroLip = 56.0 + Math.Sin(sx * 0.042 - 0.8) * 4.8 + Math.Cos(sx * 0.095) * 2.0;

        // 3) East Stepped-Up Barrel Cactus Shelf (sx 4365..4508): Barrel Cactus (4416,788) sits ~1.2m higher!
        double eastBarrelW = SmoothStep(4352.0, 4378.0, sx) * (1.0 - SmoothStep(4494.0, 4518.0, sx));
        double eastBarrelY = EastBarrelLedgeDepth;
        double eastBarrelLip = 58.0 + Math.Cos(sx * 0.056 + 1.1) * 4.2 + Math.Sin(sx * 0.12) * 1.8;

        // 4) Far-East Shelf (sx >= 4545): separated by the dramatic vertical dark rock chimney at sx ≈ 4520..4545!
        double farEastW = SmoothStep(4538.0, 4566.0, sx);
        double farEastY = FarEastLedgeDepth;
        double farEastLip = 56.0 + Math.Sin(sx * 0.045 + 2.0) * 4.5;

        double sumW = westW + eastSaguaroW + eastBarrelW + farEastW;
        double totalW = Math.Clamp(sumW, 0.0, 1.0);
        if (totalW < 1e-4)
            return (0.0, AbyssDepth, 14.0, 14.0);

        double norm = 1.0 / sumW;
        double shelfY = (westW * WestLedgeDepth + eastSaguaroW * eastSaguaroY + eastBarrelW * eastBarrelY + farEastW * farEastY) * norm;
        double startDn = (westW * 12.0 + eastSaguaroW * 14.0 + eastBarrelW * 14.0 + farEastW * 14.0) * norm;
        double lipDn = (westW * westLip + eastSaguaroW * eastSaguaroLip + eastBarrelW * eastBarrelLip + farEastW * farEastLip) * norm;
        return (totalW, shelfY, startDn, lipDn);
    }

    /// <summary>
    /// Evaluates the high-resolution sculpted 3D canyon elevation (Y in meters, &lt;= 0) at OriginalScreen
    /// coordinate <paramref name="sx"/>, <paramref name="sy"/>.
    /// Produces sheer striated North &amp; South cliff walls, four crisp flat-topped protruding mid-cliff
    /// ledges (saliências) with overhanging drops underneath, an East vertical rock chimney slot, and a
    /// 14.2m deep central abyssal chasm directly beneath the suspension bridge.
    /// </summary>
    public static float EvaluateCanyonElevation(double sx, double sy)
    {
        double ny = NorthRimScreenY(sx);
        double syRim = SouthRimScreenY(sx);
        if (sy <= ny || sy >= syRim) return 0f;

        double dn = sy - ny;       // screen-Y pixels south of North Rim
        double ds = syRim - sy;    // screen-Y pixels north of South Rim

        // 1) Central deep sheer vertical drop (used directly beneath the bridge and inside the East slot chimney)
        double tCenterDrop = SmoothStep(0.0, 22.0, dn);
        double yAbyss = AbyssDepth * Math.Pow(tCenterDrop, 0.78);

        // 2) Protruding sunlit flat-topped cliff shelves (saliências!)
        var (ledgeW, shelfY, startDn, lipDn) = SampleNorthLedgeProfile(sx);
        double yLedge;
        if (dn < startDn)
        {
            // Sheer ~80-degree vertical upper petroglyph cliff dropping sharply from North Rim to the shelf back crease
            double t = SmoothStep(0.0, startDn, dn);
            yLedge = shelfY * Math.Pow(t, 0.78);
        }
        else if (dn <= lipDn)
        {
            // Dead-flat sunlit rocky-earth shelf top with a crisp slight sandstone lip roll-over right at the front edge
            double t = (dn - startDn) / Math.Max(1.0, lipDn - startDn);
            double microBumps = Math.Sin(sx * 0.14 + dn * 0.22) * 0.04;
            double lipRoll = SmoothStep(0.88, 1.0, t) * (-0.18);
            yLedge = shelfY - 0.04 * t + microBumps + lipRoll;
        }
        else
        {
            // Sheer cliff wall plunging straight downward underneath the protruding shelf lip into the abyss!
            double dropSpan = 16.0;
            double t = SmoothStep(lipDn, lipDn + dropSpan, dn);
            yLedge = LerpSmooth(shelfY - 0.22, -13.8, Math.Pow(t, 0.76));
        }

        double yNorth = yAbyss * (1.0 - ledgeW) + yLedge * ledgeW;

        // Broad flat dark rocky ravine floor bed at the bottom of the central chasm (around the white bone04 skeleton)
        double skelShelfW = Math.Exp(-Math.Pow((sx - 3984.0) / 88.0, 2.0))
                          * SmoothStep(26.0, 48.0, dn) * (1.0 - SmoothStep(140.0, 185.0, dn));
        yNorth = yNorth * (1.0 - skelShelfW * 0.72) + RavineSkeletonDepth * (skelShelfW * 0.72);

        // 3) South Wall sheer ascent back to Y = 0 over the southernmost 24px before SouthRim
        double southRise = SmoothStep(0.0, 24.0, ds);
        double y = yNorth * Math.Pow(southRise, 0.78);

        // 4) Geological vertical sandstone/basalt fluting on sheer cliff walls (cleanly damped across flat shelf tops & creases!)
        double edgeFade = SmoothStep(2.0, 12.0, dn) * SmoothStep(2.0, 12.0, ds);
        double shelfQuietZone = ledgeW * SmoothStep(startDn - 6.0, startDn + 2.0, dn) * (1.0 - SmoothStep(lipDn - 2.0, lipDn + 6.0, dn));
        double flute = Math.Sin(sx * 0.085 + Math.Sin(sy * 0.03) * 1.4) * 0.36
                     + Math.Sin(sx * 0.19 - 0.9) * 0.20
                     + Math.Cos(sx * 0.042 + sy * 0.048) * 0.22;
        y += flute * edgeFade * (1.0 - shelfQuietZone * 0.96);

        return (float)Math.Min(0.0, y);
    }

    /// <summary>
    /// Computes the exact 3D intersection where the canonical isometric camera ray through original Fallout 2
    /// ground point (<paramref name="sx"/>, <paramref name="sy"/>, Y = 0) first strikes our sculpted 3D canyon
    /// surface (<see cref="EvaluateCanyonElevation"/>).
    /// Returns <see langword="null"/> if the ray never descends below ground inside the canyon.
    /// </summary>
    public static float? MarchCameraRayToCanyonSurface(double sx, double sy)
    {
        // Along the canonical camera ray descending by depth h >= 0 (Y = -h):
        //   sx_ray = sx (invariant!)
        //   sy_ray(h) = sy - h * ScreenYPerMeterY
        // We seek the first h > 0 where -h <= EvaluateCanyonElevation(sx, sy_ray(h)).
        const double step = 0.12;
        const double maxDepth = 15.0;
        double prevH = 0.0;
        double prevDiff = 0.0 - EvaluateCanyonElevation(sx, sy); // >= 0 at h = 0

        for (double h = step; h <= maxDepth; h += step)
        {
            double syRay = sy - h * ScreenYPerMeterY;
            double surfY = EvaluateCanyonElevation(sx, syRay);
            double diff = (-h) - surfY; // rayY - surfY: transitions from > 0 (above) to <= 0 (hit!)
            if (diff <= 0.0)
            {
                // Refine intersection to < 0.001m via 10 binary search iterations
                double lo = prevH, hi = h;
                for (int it = 0; it < 10; it++)
                {
                    double mid = (lo + hi) * 0.5;
                    double midSurf = EvaluateCanyonElevation(sx, sy - mid * ScreenYPerMeterY);
                    if ((-mid) <= midSurf) hi = mid;
                    else lo = mid;
                }
                return (float)(-(lo + hi) * 0.5);
            }
            prevH = h;
            prevDiff = diff;
        }
        return null;
    }

    /// <summary>
    /// Projects any <c>arbridge.map</c> scenery object inside the canyon (West/East mid-cliff ledges &amp; deep
    /// ravine floor skeleton) along the exact canonical camera ray until it touches the sculpted 3D rock shelf!
    /// Guarantees 0.000m solid grounding (never floating!) and 0.000px drift from original Fallout 2 hexes.
    /// Returns <see langword="null"/> for plateau props (which remain at Y = 0).
    /// </summary>
    public static (GroundPoint ShiftedLocalPos, float TargetY)? ProjectPropToCanyonLedge(GroundPoint localPos, GroundPoint mapOrigin, int pid)
    {
        var abs = new GroundPoint(localPos.X + mapOrigin.X, localPos.Z + mapOrigin.Z);
        var (sx, sy) = FalloutGrid.OriginalScreen(abs);
        double ny = NorthRimScreenY(sx);
        double syRim = SouthRimScreenY(sx);

        // Props outside the canyon rims (on North plateau, South plateau, or right on rim lips) remain at Y = 0!
        if (sy <= ny + 18.0 || sy >= syRim - 18.0) return null;

        float? hitY = MarchCameraRayToCanyonSurface(sx, sy);
        if (!hitY.HasValue || hitY.Value > -0.25f) return null;

        float targetY = hitY.Value;
        // Shift along exact canonical camera view ray so screen projection (sx, sy) changes by 0.000 px!
        double northShiftMeters = (-targetY) * RayNorthPerMeterDown;
        var shiftedLocal = new GroundPoint(
            localPos.X + ScreenNorthX * northShiftMeters,
            localPos.Z + ScreenNorthZ * northShiftMeters);
        return (shiftedLocal, targetY);
    }

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    private static double LerpSmooth(double a, double b, double t)
    {
        double c = Math.Clamp(t, 0.0, 1.0);
        double s = c * c * (3.0 - 2.0 * c);
        return a + (b - a) * s;
    }
}
