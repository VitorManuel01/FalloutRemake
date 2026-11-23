using System;

namespace FalloutRemake.Geometry;

/// <summary>
/// Pure .NET architectural dimensions, anchor offsets, canonical <c>artemple.int</c> start coordinates,
/// perimeter forest mask, and walkable central-staircase height profile for the Temple of Trials Entrance
/// (<c>maps/artemple.map</c>, Map 126) using <c>Assets/Arroyo/Overhaul/ArroyoTempleEntrance.glb</c>.
/// Keeps Fallout 2 hex navigation, blockers, exit grids and checkpoints untouched while letting actors start
/// halfway up the 3D central steps (<c>hex 17488, rot 5</c>), climb cleanly onto the upper stone landing
/// (<c>hex 16486</c>) and walk into the recessed arched doorway (<c>hexes 15887/15885/15686</c>).
/// </summary>
public static class ArroyoTempleEntrance
{
    /// <summary>
    /// Canonical Fallout 2 New Game starting hex from <c>scripts/artemple.int</c> <c>map_enter_p_proc</c>:
    /// <c>override_map_start(17488 % 200, 87, 0, 5)</c> -> tile 17488 (row 87, col 88), elev 0, rot 5 (facing NW up the stairs).
    /// </summary>
    public const int CanonicalStartHex = 17488;
    public const int CanonicalStartRotation = 5;

    /// <summary>Normalized unit-GLB horizontal span between Left and Right stone brazier centers.</summary>
    public const float UnitBrazierHalfSpan = 0.25735f;

    /// <summary>Normalized unit-GLB rim height of the Left and Right stone brazier bowls.</summary>
    public const float UnitBrazierRimY = 0.1194f;

    /// <summary>Normalized unit-GLB inner floor height of the stone brazier bowls.</summary>
    public const float UnitBrazierInnerY = 0.0880f;

    /// <summary>Normalized unit-GLB upper stone landing &amp; doorway hallway floor height.</summary>
    public const float UnitLandingFloorY = 0.0851f;

    /// <summary>Horizontal X scale locking the 3D stone braziers onto Fallout 2's 13.856m brazier span (tiles 17294 &amp; 17278).</summary>
    public const float ScaleX = 26.92f;

    /// <summary>Vertical Y scale preserving monumental facade proportions (~14.0m tall) with comfortable step rise.</summary>
    public const float ScaleY = 24.50f;

    /// <summary>Depth Z scale spanning cleanly from row 89 bottom steps through row 78 doorway exits inside the hollow hall.</summary>
    public const float ScaleZ = 28.40f;

    /// <summary>Subtle base embed into Arroyo's desert floor so plinths and the bottom step meet the sand cleanly.</summary>
    public const float SinkY = 0.24f;

    /// <summary>
    /// Westward (-X) offset from the midpoint of Fallout 2's firepit sprites (<c>X = +5.193</c>) to align the
    /// 3D central staircase harmoniously around the canonical <c>artemple.int</c> start hex <c>17488</c>
    /// (<c>X = +3.464</c>, <c>relX = -0.78m</c> — matching original Fallout 2's stair framing) while keeping
    /// <c>arcaves</c> return hex <c>16486</c> (<c>relX = +0.95m</c>) and all 3 doorway exits (<c>15887/15686/15885</c>)
    /// cleanly inside the hollow arched doorway hall (<c>±2.20m</c>).
    /// </summary>
    public const float AnchorXOffsetFromFirepits = -0.95f;

    /// <summary>
    /// Southward (+Z) offset from Fallout 2's original firepit sprite anchor row (<c>Z = -6.00</c>, tiles 17294/17278)
    /// to the 3D brazier pedestal centerline (<c>Z = -2.80</c>), locking:
    /// <list type="bullet">
    ///   <item>Front stair tips onto the row 90 blocker edge (<c>Z ≈ -1.82</c>);</item>
    ///   <item>Central staircase run onto rows 89..84 (<c>Z = -3.37 .. -7.95</c>), placing the canonical New Game start
    ///   <c>hex 17488</c> (<c>Z = -5.00</c>) and <c>hex 17487</c> (<c>Z = -5.50</c>) squarely halfway up the stone steps;</item>
    ///   <item>Upper flat stone floor &amp; hollow doorway hall onto rows 84..78 (<c>Z = -7.95 .. -15.10</c>), covering
    ///   <c>arcaves</c> return hex <c>16486</c> (<c>Z = -10.00</c>) and all 3 doorway exit hexes (<c>15887/15885/15686</c>, <c>Z = -13.5..-14.0</c>).</item>
    /// </list>
    /// </summary>
    public const float AnchorZOffsetFromFirepits = 3.20f;

    /// <summary>Default local anchor on <c>artemple.map</c> (midpoint of tiles 17294/17278 plus architectural X/Z offsets).</summary>
    public static readonly GroundPoint DefaultAnchor = new(5.193 + AnchorXOffsetFromFirepits, -2.800);

    /// <summary>World-meter height of the flat upper stone landing and doorway interior floor.</summary>
    public const float LandingFloorY = UnitLandingFloorY * ScaleY - SinkY; // ~1.845m

    /// <summary>World-meter height of the stone brazier bowl rims.</summary>
    public const float BrazierRimY = UnitBrazierRimY * ScaleY - SinkY; // ~2.685m

    /// <summary>World-meter height where the brazier glowing ember bed &amp; flame base rest inside the stone bowl.</summary>
    public const float BrazierEmberY = (UnitBrazierInnerY + 0.016f) * ScaleY - SinkY; // ~2.308m

    /// <summary>World-meter half-distance from architectural center X to each stone brazier bowl.</summary>
    public const float BrazierHalfSpan = UnitBrazierHalfSpan * ScaleX; // ~6.928m

    /// <summary>Relative Z (from temple anchor) where the bottom central stone step rises from the desert plaza.</summary>
    public const float StairBottomRelZ = -0.57f;

    /// <summary>Relative Z (from temple anchor) where the central staircase reaches the flat upper landing.</summary>
    public const float StairTopRelZ = -5.15f;

    /// <summary>Relative Z (from temple anchor) at the rear of the hollow doorway entrance hall.</summary>
    public const float TunnelBackRelZ = -12.30f;

    /// <summary>Half-width of the walkable central staircase &amp; doorway corridor in meters.</summary>
    public const float StairCorridorHalfWidth = 2.75f;

    /// <summary>
    /// Samples the walkable visual floor elevation (meters above <c>Y = 0</c>) for an actor, route marker, or
    /// doorway exit highlight at layout-local ground coordinates <paramref name="localPos"/>.
    /// Returns <c>0</c> everywhere outside the central Temple staircase &amp; doorway corridor.
    /// </summary>
    public static float SampleWalkableY(GroundPoint localPos, GroundPoint anchor)
    {
        double relX = Math.Abs(localPos.X - anchor.X);
        if (relX > StairCorridorHalfWidth + 0.40) return 0f;

        double relZ = localPos.Z - anchor.Z;
        if (relZ >= StairBottomRelZ || relZ < TunnelBackRelZ) return 0f;

        float rawY;
        if (relZ <= StairTopRelZ)
        {
            rawY = LandingFloorY;
        }
        else
        {
            double t = (StairBottomRelZ - relZ) / (StairBottomRelZ - StairTopRelZ);
            rawY = (float)(Math.Clamp(t, 0.0, 1.0) * LandingFloorY);
        }

        if (relX > StairCorridorHalfWidth)
        {
            double edgeT = 1.0 - (relX - StairCorridorHalfWidth) / 0.40;
            rawY *= (float)Math.Clamp(edgeT, 0.0, 1.0);
        }
        return rawY;
    }

    /// <summary>
    /// Intersects a 3D picking ray against the elevated Temple central staircase ramp and upper doorway landing
    /// before falling back to the flat <c>Y = 0</c> desert ground plane, so clicking directly on the 3D stone steps
    /// or inside the dark arched doorway selects the exact Fallout 2 hex underneath the cursor.
    /// </summary>
    public static bool TryIntersectWalkableSurface(
        double ox, double oy, double oz,
        double dx, double dy, double dz,
        GroundPoint anchor,
        out GroundPoint hitLocal)
    {
        hitLocal = default;
        double bestT = double.PositiveInfinity;
        bool found = false;

        // 1) Upper flat stone landing & recessed doorway hall plane: y = LandingFloorY
        if (Math.Abs(dy) > 1e-6)
        {
            double t = (LandingFloorY - oy) / dy;
            if (t > 0.0 && t < bestT)
            {
                double hx = ox + dx * t;
                double hz = oz + dz * t;
                double relX = Math.Abs(hx - anchor.X);
                double relZ = hz - anchor.Z;
                if (relX <= StairCorridorHalfWidth && relZ <= StairTopRelZ + 0.05 && relZ >= TunnelBackRelZ)
                {
                    bestT = t;
                    hitLocal = new GroundPoint(hx, hz);
                    found = true;
                }
            }
        }

        // 2) Sloped central staircase plane: y = slope * (zBottom - z)
        double zBottom = anchor.Z + StairBottomRelZ;
        double zTop = anchor.Z + StairTopRelZ;
        double slope = LandingFloorY / (zBottom - zTop);
        double denom = dy + slope * dz;
        if (Math.Abs(denom) > 1e-6)
        {
            double t = -(oy + slope * (oz - zBottom)) / denom;
            if (t > 0.0 && t < bestT)
            {
                double hx = ox + dx * t;
                double hz = oz + dz * t;
                double relX = Math.Abs(hx - anchor.X);
                if (relX <= StairCorridorHalfWidth && hz <= zBottom + 0.05 && hz >= zTop - 0.05)
                {
                    bestT = t;
                    hitLocal = new GroundPoint(hx, hz);
                    found = true;
                }
            }
        }

        return found;
    }

    /// <summary>Returns true if <paramref name="localPos"/> lies inside the Temple facade or central stair apron where random grass/cacti must not sprout.</summary>
    public static bool IsInsideTempleFootprint(GroundPoint localPos, GroundPoint anchor)
    {
        double rx = localPos.X - anchor.X;
        double rz = localPos.Z - anchor.Z;
        if (rx >= -12.6 && rx <= 12.6 && rz >= -16.8 && rz <= 2.2) return true;
        if (rx >= -4.2 && rx <= 4.2 && rz > 2.2 && rz <= 4.6) return true;
        return false;
    }

    /// <summary>
    /// Original-screen Y contour of the continuous Arroyo mountain cliff foot flanking the Temple Entrance
    /// (matching Fallout 2 RPU widescreen framing from far-left ultrawide <c>sx=2400</c> across to far-right <c>sx=5700</c>).
    /// Points with <c>sy &lt; TempleCliffFootScreenY(sx)</c> lie up on/behind the rock cliff face.
    /// </summary>
    public static double CliffFootScreenY(double sx)
    {
        // West cliff wing runs diagonally down-left behind the western cactus/forest border (sx < 3820):
        // at sx=3750 -> sy=395; at sx=3250 -> sy=475; at sx=2600 -> sy=575
        if (sx < 3820.0)
            return 390.0 + (3820.0 - sx) * 0.155;
        // Temple facade central bay (sx 3820..4380): front stair/brazier line slopes from sy=390 down to sy=295
        if (sx <= 4380.0)
        {
            double t = (sx - 3820.0) / (4380.0 - 3820.0);
            return 390.0 - t * 95.0;
        }
        // East cliff wing rises smoothly up-right behind the right conical tower & eastern grove (sx > 4380):
        // at sx=4380 -> sy=295; at sx=4950 -> sy=200; at sx=5550 -> sy=105
        return Math.Max(75.0, 295.0 - (sx - 4380.0) * 0.165);
    }

    /// <summary>
    /// Returns true if Fallout 2 original screen coordinate <c>(sx, sy)</c> belongs to the authentic open sandy
    /// Temple courtyard, Klint's clearing, or the SW Arroyo Village exit clearing (which must remain clear of
    /// perimeter forest trees &amp; dense brush, matching original Fallout 2 <c>artemple.map</c>).
    /// </summary>
    public static bool IsInsideOpenCourtyardOrPath(double sx, double sy)
    {
        // 1) Central Temple sandy forecourt in front of the stairs & braziers (around EnteringTile 18492 = 4064, 476)
        double dxPlaza = (sx - 4085.0) / 330.0;
        double dyPlaza = (sy - 468.0) / 114.0;
        if (dxPlaza * dxPlaza + dyPlaza * dyPlaza <= 1.0) return true;

        // Extra pocket directly in front of the left brazier & steps (sx 3755..4380, sy CliffFoot..532)
        if (sx >= 3755.0 && sx <= 4380.0 && sy >= CliffFootScreenY(sx) - 10.0 && sy <= 532.0) return true;

        // 2) Winding sandy trail from central plaza down past Klint (4048, 680) to the SW Village exit (3952, 848)
        // Segment A: plaza (4085, 520) -> Klint clearing (4048, 680)
        if (DistToSegment(sx, sy, 4085.0, 520.0, 4048.0, 680.0) <= 82.0) return true;
        // Klint + Skull Pole + Rock clearing pocket
        double dkX = (sx - 4030.0) / 106.0;
        double dkY = (sy - 680.0) / 74.0;
        if (dkX * dkX + dkY * dkY <= 1.0) return true;
        // Segment B: Klint (4020, 695) -> SW Village exit clearing (3885, 868)
        if (DistToSegment(sx, sy, 4020.0, 695.0, 3885.0, 868.0) <= 92.0) return true;

        // 3) SW Arroyo Village exit grid clearing (tiles 21514..24711, sx 3670..4115, sy 760..975)
        double deX = (sx - 3885.0) / 235.0;
        double deY = (sy - 868.0) / 112.0;
        if (deX * deX + deY * deY <= 1.0) return true;

        return false;
    }

    /// <summary>
    /// Returns true if Fallout 2 original screen coordinate <c>(sx, sy)</c> belongs to the lush surrounding Arroyo
    /// desert forest framing the Temple courtyard (west, east, upper-right cliff-foot, and south/bottom-left flanks).
    /// Shared by both <c>ArroyoTempleEntrancePreview</c> (woodland MultiMeshes) and <c>ArroyoTerrainPreview</c>
    /// (churned living desert soil under the forest).
    /// </summary>
    public static bool IsPerimeterForestZone(double sx, double sy)
    {
        if (sy < CliffFootScreenY(sx) + 12.0) return false;
        if (IsInsideOpenCourtyardOrPath(sx, sy)) return false;
        return sx >= 2420.0 && sx <= 5720.0 && sy <= 1320.0;
    }

    private static double DistToSegment(double px, double py, double ax, double ay, double bx, double by)
    {
        double vx = bx - ax, vy = by - ay;
        double len2 = vx * vx + vy * vy;
        double t = len2 > 1e-6 ? Math.Clamp(((px - ax) * vx + (py - ay) * vy) / len2, 0.0, 1.0) : 0.0;
        double dx = px - (ax + t * vx);
        double dy = py - (ay + t * vy);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
