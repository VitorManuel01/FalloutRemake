using System.Buffers.Binary;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

internal static class TempleArchitectureTests
{
    static int Tile(int column, int row) => row * 200 + 199 - column;
    static readonly GroundPoint Origin = FalloutGrid.HexCenter(28906);
    static GroundPoint At(int tile) => FalloutGrid.HexCenter(tile) - Origin;
    static bool Drawn(WallPlan plan, GroundPoint point, double margin) => plan.Pieces.Any(p => p.Contains(point, margin));
    static WallSegment X(double from, double to, double z) => new(WallAxis.X, new(from, z), new(to, z));
    static WallSegment Z(double from, double to, double x) => new(WallAxis.Z, new(x, from), new(x, to));
    static WallSource Wall(int tile, params WallSegment[] segments) => new(tile, WallArtShape.Line, segments);
    static bool Walls(ArchitecturePiece p) => p.Module is ArchitectureModule.Wall1 or ArchitectureModule.Wall2 or ArchitectureModule.Wall4
        or ArchitectureModule.End1 or ArchitectureModule.End2;
    static double Half => TempleArchitecture.WallHalfThickness;

    public static void Run(Action<string, Action> check)
    {
        check("wall footprint reads the sprite base with the CE projection slopes: one line, a corner, ground round trip", () =>
        {
            foreach (var point in new[] { new GroundPoint(0, 0), new GroundPoint(12.3, -4.5), new GroundPoint(-7, 33) })
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(point);
                GroundPoint back = WallFootprint.Ground(sx, sy);
                if (Math.Abs(back.X - point.X) > 1e-9 || Math.Abs(back.Z - point.Z) > 1e-9) throw new Exception("Screen inverse failed.");
            }
            int tile = Tile(100, 100);
            // Silhouette bottoms (row per column) climbing a quarter pixel per pixel: one world-X line.
            int[] xLine = Enumerable.Range(0, 32).Select(x => 40 - x / 4).ToArray();
            WallSegment[] one = WallFootprint.Of(new SpriteSilhouette(32, 48, 0, 0, xLine), tile, 0, 0, Origin);
            if (one.Length != 1 || one[0].Axis != WallAxis.X || one[0].A.Z != one[0].B.Z || one[0].To - one[0].From < .5) throw new Exception("X wall base misread.");
            // Dropping three quarters, then climbing a quarter: a Z face then an X face (a pilaster corner).
            int[] corner = Enumerable.Range(0, 24).Select(x => 20 + x * 3 / 4).Concat(Enumerable.Range(1, 24).Select(x => 38 - x / 4)).ToArray();
            WallSegment[] two = WallFootprint.Of(new SpriteSilhouette(corner.Length, 64, 0, 0, corner), tile, 0, 0, Origin);
            if (two.Length != 2 || two[0].Axis != WallAxis.Z || two[1].Axis != WallAxis.X) throw new Exception("Corner base misread.");
            if (WallFootprint.Of(new SpriteSilhouette(4, 4, 0, 0, new[] { -1, -1, 2, -1 }), tile, 0, 0, Origin).Length != 0) throw new Exception("A one-pixel base made a wall.");
        });
        check("sprite silhouette decodes the first FRM frame: lowest opaque row per column and the CE placement shift", () =>
        {
            var b = new byte[62 + 12 + 12];
            BinaryPrimitives.WriteInt32BigEndian(b, 4); BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(8), 1);
            BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(10), 3); BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(22), -5);
            BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(58), 24);
            BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(62), 4); BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(64), 3);
            BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(66), 12); BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(70), 1); BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(72), -2);
            byte[] pixels = { 0, 7, 0, 0, 7, 7, 0, 0, 0, 7, 0, 0 };
            pixels.CopyTo(b, 74);
            var sprite = SpriteSilhouette.Decode(new GameResource("art/walls/test.frm", "test", b), 3);
            if (sprite.Width != 4 || sprite.Height != 3 || sprite.ShiftX != 4 || sprite.ShiftY != -7 || !sprite.Bottom.SequenceEqual(new[] { 1, 2, -1, -1 }))
                throw new Exception("Silhouette mismatch.");
            try { SpriteSilhouette.Decode(new GameResource("x", "x", b[..70])); throw new Exception("Truncated FRM accepted."); }
            catch (InvalidDataException) { }
        });
        check("temple kit plan chains touching sprite bases into one thin wall whose front face is the base", () =>
        {
            int a = Tile(80, 130), b = Tile(81, 130), c = Tile(82, 130);
            WallPlan plan = TempleArchitecture.PlanWalls(new[] { Wall(a, X(0, .6, 5)), Wall(b, X(.62, 1.2, 5.06)), Wall(c, X(1.5, 2.1, 4.97)) }, Origin);
            WallRun run = plan.Runs.Single();
            // Free ends stop at the last sprite; only an end meeting a line of the other axis runs half a wall further.
            if (run.Axis != WallAxis.X || Math.Abs(run.Start.X) > 1e-9 || Math.Abs(run.End.X - 2.1) > 1e-9) throw new Exception("Line ends mismatch.");
            // Both free ends are finished by the kit's end pieces, turned outward.
            ArchitecturePiece[] ends = plan.Pieces.Where(p => p.Module is ArchitectureModule.End1 or ArchitectureModule.End2).ToArray();
            if (ends.Length != 2 || !ends.Any(e => Math.Abs(e.Origin.X) < 1e-9 && e.Direction.X > 0) || !ends.Any(e => Math.Abs(e.Origin.X - 2.1) < 1e-9 && e.Direction.X < 0))
                throw new Exception("Free ends are not finished by end pieces.");
            if (Math.Abs(run.Start.Z - (5.01 - Half)) > .02) throw new Exception("Front face is not on the sprite base.");
            double walls = plan.Pieces.Where(Walls).Sum(p => p.Length);
            if (Math.Abs(walls - run.Length) > 1e-9 || plan.Pieces.Any(p => p.ThicknessScale != 1)) throw new Exception("Wall modules do not span one thin line.");
            foreach (int t in new[] { a, b, c }) if (!plan.Covers(t)) throw new Exception("Source wall not represented.");
            // Thin: stone from the base back one wall thickness, nothing in front of the face or a row behind it.
            if (!Drawn(plan, new GroundPoint(1, 5 - Half), 0) || Drawn(plan, new GroundPoint(1, 5.15), 0) || Drawn(plan, new GroundPoint(1, 4.4), 0))
                throw new Exception("Wall is not one thin line behind its base.");
            if (plan.Pieces.Any(p => p.Module == ArchitectureModule.Pillar)) throw new Exception("Plain walls received pillars.");
            // A doorway-wide gap (over the 0.8 that closes) or another line half a row away stays a separate wall.
            WallPlan apart = TempleArchitecture.PlanWalls(new[] { Wall(a, X(0, .6, 5)), Wall(b, X(1.6, 2.2, 5)), Wall(c, X(0, .6, 5.5)) }, Origin);
            if (apart.Runs.Length != 3) throw new Exception("Separate lines were merged.");
            // A Z line's front faces +X, so its center lies half a wall toward -X.
            WallPlan side = TempleArchitecture.PlanWalls(new[] { Wall(a, Z(0, 2, 3)) }, Origin);
            if (Math.Abs(side.Runs.Single().Start.X - (3 - Half)) > 1e-9) throw new Exception("Z wall is not behind its base.");
        });
        check("temple kit plan closes corners on the far face without stubs and puts continuing lines on one axis", () =>
        {
            // A corner sprite whose X base runs 0.7 past the Z wall: the X line ends on the Z wall's far face.
            var corner = new[] { Wall(Tile(80, 130), X(0, 2.7, 5)), Wall(Tile(82, 128), Z(2, 4.6, 2)) };
            WallPlan plan = TempleArchitecture.PlanWalls(corner, Origin);
            // The kit's L takes the crossing of the center lines, its arms along the two lines; no stub past the Z wall.
            double xLine = 5 - Half, zLine = 2 - Half;
            ArchitecturePiece joint = plan.Pieces.Single(p => p.Joint);
            if (joint.Module is not (ArchitectureModule.Corner1 or ArchitectureModule.Corner2) || Math.Abs(joint.Origin.X - zLine) > 1e-9 || Math.Abs(joint.Origin.Z - xLine) > 1e-9
                || !joint.Arms.Any(a => a.X < 0) || !joint.Arms.Any(a => a.Z < 0)) throw new Exception("Corner joint misplaced or turned.");
            if (Drawn(plan, new GroundPoint(zLine + Half + .15, xLine), 0)) throw new Exception("Stub left past the corner.");
            for (double t = 0; t <= zLine; t += .05) if (!Drawn(plan, new GroundPoint(t, xLine), 0)) throw new Exception($"Gap along X at {t:F2}.");
            for (double t = 2; t <= xLine; t += .05) if (!Drawn(plan, new GroundPoint(zLine, t), 0)) throw new Exception($"Gap along Z at {t:F2}.");
            // A crossing line makes the kit's cross; a line ending on another's side makes its T.
            WallPlan cross = TempleArchitecture.PlanWalls(new[] { Wall(Tile(80, 130), X(0, 4, 5)), Wall(Tile(82, 128), Z(2, 8, 2)) }, Origin);
            WallPlan tee = TempleArchitecture.PlanWalls(new[] { Wall(Tile(80, 130), X(0, 4, 5)), Wall(Tile(82, 128), Z(1, 5, 2)) }, Origin);
            if (cross.Pieces.Single(p => p.Joint).Arms.Length != 4 || tee.Pieces.Single(p => p.Joint).Arms.Length != 3) throw new Exception("Cross or T not recognized.");
            // Two lines continuing each other a few centimetres apart across: one axis, gap closed.
            WallPlan aligned = TempleArchitecture.PlanWalls(new[] { Wall(Tile(80, 130), X(0, 2, 5)), Wall(Tile(83, 130), X(2.3, 4, 5.12)) }, Origin);
            if (aligned.Runs.Select(r => r.Start.Z).Distinct().Count() != 1) throw new Exception("Continuing lines kept two axes.");
            for (double t = 0; t <= 4; t += .05) if (!Drawn(aligned, new GroundPoint(t, aligned.Runs[0].Start.Z), 0)) throw new Exception($"Gap left at {t:F2}.");
        });
        check("temple kit plan draws an alcove partition as one thin wall: its blocker row never becomes a second wall", () =>
        {
            // arcaves elevation 0, row 63: temple37 02 41 02 38 bases (one X line) crossing the spine (Z); the block.frm row
            // below is not a source wall, so nothing is drawn between the partition and that row.
            double line = 3, spine = 1.3;
            var partition = Enumerable.Range(0, 5).Select(i => Wall(Tile(129 + i, 63), X(-.4 + i * .6, .2 + i * .6, line))).ToList();
            partition.Add(Wall(Tile(131, 65), Z(line, line + 2, spine)));
            WallPlan plan = TempleArchitecture.PlanWalls(partition, Origin);
            if (plan.Pieces.Count(p => p.Joint) != 1) throw new Exception("Partition crossing is not one joint.");
            for (double x = 0; x <= 2.4; x += .1)
                if (Drawn(plan, new GroundPoint(x, line + .5), 0) && Math.Abs(x - (spine - Half)) > Half + .01) throw new Exception($"Second wall drawn behind the partition at {x:F1}.");
            if (plan.Pieces.Any(p => p.Module == ArchitectureModule.Pillar)) throw new Exception("Partition ends received pillars.");
        });
        check("temple kit plan spans iron arch halves with one passage arch and cuts the wall line around it", () =>
        {
            int left = Tile(80, 130), right = Tile(84, 130), w1 = Tile(78, 130), w2 = Tile(86, 130);
            var sources = new[] { Wall(w1, X(-2, 0, 2)), new WallSource(left, WallArtShape.ArchHalfX, new[] { X(0, .6, 2) }),
                new WallSource(right, WallArtShape.ArchHalfX, new[] { X(2.4, 3, 2) }), Wall(w2, X(3, 5, 2)) };
            WallPlan plan = TempleArchitecture.PlanWalls(sources, Origin);
            ArchitecturePiece arch = plan.Pieces.Single(p => p.Module == ArchitectureModule.PassageArch);
            if (arch.Direction != new GroundPoint(1, 0) || Math.Abs(arch.Origin.X) > 1e-9 || Math.Abs(arch.Length - 3) > 1e-9 || Math.Abs(arch.Origin.Z - (2 - Half)) > 1e-9
                || !arch.Tiles.Contains(left) || !arch.Tiles.Contains(right)) throw new Exception("Passage arch is off its halves.");
            if (Drawn(plan, new GroundPoint(1.5, 2 - Half), .1) || !Drawn(plan, new GroundPoint(.1, 2 - Half), 0)) throw new Exception("Arch opening or jamb mismatch.");
            foreach (ArchitecturePiece wall in plan.Pieces.Where(Walls))
            {
                double a = wall.Origin.X, b = wall.Origin.X + wall.Direction.X * wall.Length;
                if (Math.Max(a, b) > 1e-6 && Math.Min(a, b) < 3 - 1e-6) throw new Exception("Wall module runs into the passage.");
            }
            // A lone half is plain wall.
            WallPlan lone = TempleArchitecture.PlanWalls(sources.Take(2), Origin);
            if (lone.Pieces.Any(p => p.Module == ArchitectureModule.PassageArch) || !lone.Covers(left)) throw new Exception("Lone arch half mishandled.");
        });
        check("temple kit plan centers door archways on the door hex along the wall line beside it", () =>
        {
            int door = Tile(88, 130);
            GroundPoint hex = At(door);
            double baseZ = hex.Z + .3;
            var sources = new[] { Wall(Tile(85, 130), X(hex.X - 3, hex.X - 1.2, baseZ)), Wall(Tile(91, 130), X(hex.X + 1.2, hex.X + 3, baseZ)) };
            WallPlan plan = TempleArchitecture.PlanWalls(sources, Origin, new[] { door });
            ArchitecturePiece arch = plan.Pieces.Single(p => p.Module == ArchitectureModule.DoorArch);
            double half = TempleArchitecture.ArchLength / 2;
            if (arch.Tiles[0] != door || arch.Direction != new GroundPoint(1, 0) || Math.Abs(arch.Origin.X - (hex.X - half)) > 1e-9 || Math.Abs(arch.Origin.Z - (baseZ - Half)) > 1e-9)
                throw new Exception("Door arch is off the door or the wall line.");
            if (Drawn(plan, hex, .1)) throw new Exception("Stone over the door hex.");
            if (plan.Pieces.Where(Walls).Any(w => Math.Max(w.Origin.X, w.At(w.Length).X) > hex.X - half + 1e-6 && Math.Min(w.Origin.X, w.At(w.Length).X) < hex.X + half - 1e-6))
                throw new Exception("Wall module runs into the door archway.");
            // acavedr4 frames: a temple33/34 pair around the door is wall from end to end, cut by the door archway.
            int f1 = Tile(86, 130), f2 = Tile(90, 130);
            var framed = new[] { new WallSource(f1, WallArtShape.ArchHalfX, new[] { X(hex.X - 2.6, hex.X - 2, baseZ) }),
                new WallSource(f2, WallArtShape.ArchHalfX, new[] { X(hex.X + 2, hex.X + 2.6, baseZ) }) };
            WallPlan frame = TempleArchitecture.PlanWalls(framed, Origin, new[] { door });
            if (frame.Pieces.Any(p => p.Module == ArchitectureModule.PassageArch) || frame.Pieces.Count(p => p.Module == ArchitectureModule.DoorArch) != 1
                || !frame.Covers(f1) || !frame.Covers(f2)) throw new Exception("Door frame arch halves mishandled.");
            foreach (double x in new[] { hex.X - 2.5, hex.X - 1.7, hex.X + 1.7, hex.X + 2.5 })
                if (!Drawn(frame, new GroundPoint(x, baseZ - Half), 0)) throw new Exception($"Door frame wall missing at {x - hex.X:F1}.");
        });
        check("temple kit plan puts pilasters from pilaster art behind their front corner and reads the art table", () =>
        {
            if (TempleArchitecture.ArtShape("TEMPLE33.FRM") != WallArtShape.ArchHalfX || TempleArchitecture.ArtShape("temple36.frm") != WallArtShape.ArchHalfZ
                || TempleArchitecture.ArtShape("temple26.frm") != WallArtShape.Pillar || TempleArchitecture.ArtShape("temple98.frm") != WallArtShape.Pillar
                || TempleArchitecture.ArtShape("temple37.frm") != WallArtShape.Line || TempleArchitecture.ArtShape("ca059.frm") != WallArtShape.Line)
                throw new Exception("Art shape table mismatch.");
            int tile = Tile(90, 120);
            var pilaster = new WallSource(tile, WallArtShape.Pillar, new[] { X(.4, 1, 1), Z(.4, 1, 1) });
            ArchitecturePiece pillar = TempleArchitecture.PlanWalls(new[] { pilaster }, Origin).Pieces.Single();
            if (pillar.Module != ArchitectureModule.Pillar || Math.Abs(pillar.Origin.X - .7) > 1e-9 || Math.Abs(pillar.Origin.Z - .7) > 1e-9) throw new Exception("Pilaster center mismatch.");
            // A sprite that draws nothing is reported, not placed.
            WallPlan empty = TempleArchitecture.PlanWalls(new[] { Wall(tile) }, Origin);
            if (empty.Pieces.Length != 0 || !empty.Unplaced.SequenceEqual(new[] { tile })) throw new Exception("Empty sprite mishandled.");
        });
        check("temple kit plan mounts torch pilasters and pipe walls on the line, facing their side, with double pipes paired", () =>
        {
            var sources = Enumerable.Range(0, 10).Select(i => Wall(Tile(80 + i, 130), X(i * .6, i * .6 + .6, 5))).ToArray();
            int torch = Tile(82, 131), pipeA = Tile(86, 129), pipeB = Tile(87, 129);
            var mounts = new[] { new WallMount(torch, WallMountKind.Torch, new(1.5, 5), new(1.5, 4)),
                new WallMount(pipeA, WallMountKind.Pipe, new(4.2, 5.1), new(4.2, 6)), new WallMount(pipeB, WallMountKind.Pipe, new(5.0, 5.1), new(5.0, 6)) };
            WallPlan plan = TempleArchitecture.PlanWalls(sources, Origin, null, mounts);
            ArchitecturePiece torchWall = plan.Pieces.Single(p => p.Module == ArchitectureModule.TorchWall);
            if (Math.Abs(torchWall.Length - TempleArchitecture.MountLength) > 1e-9 || torchWall.Front != new GroundPoint(0, -1) || !torchWall.Tiles.Contains(torch)
                || Math.Abs(torchWall.At(torchWall.Length / 2).X - 1.5) > 1e-9) throw new Exception("Torch pilaster misplaced or facing the wrong side.");
            ArchitecturePiece pipes = plan.Pieces.Single(p => p.Module is ArchitectureModule.PipeWall or ArchitectureModule.PipePairWall);
            if (pipes.Module != ArchitectureModule.PipePairWall || pipes.Front != new GroundPoint(0, 1) || !pipes.Tiles.Contains(pipeA) || !pipes.Tiles.Contains(pipeB)
                || Math.Abs(pipes.At(pipes.Length / 2).X - 4.6) > 1e-9) throw new Exception("Double pipe wall mismatch.");
            // The mounted modules replace the plain wall under them; the line stays closed end to end.
            double total = plan.Pieces.Where(p => Walls(p) || p.Module is ArchitectureModule.TorchWall or ArchitectureModule.PipePairWall).Sum(p => p.Length);
            if (Math.Abs(total - 6) > 1e-9) throw new Exception("Mounted walls overlap or leave a gap.");
            for (double x = 0; x <= 6; x += .05) if (!Drawn(plan, new GroundPoint(x, 5 - Half), 0)) throw new Exception($"Gap in the mounted wall at {x:F2}.");
            WallPlan single = TempleArchitecture.PlanWalls(sources, Origin, null, mounts.Skip(1).Take(1));
            if (single.Pieces.Count(p => p.Module == ArchitectureModule.PipeWall) != 1) throw new Exception("Single pipe outlet mismatch.");
        });
        check("temple kit plan keeps walkable hexes clear: a line moves off a hex on one side and an end stops short of one", () =>
        {
            var sources = new[] { Wall(Tile(80, 130), X(0, 3, 5)) };
            // A walkable hex just in front of the face (cave rock bases come this close) and one at the far end.
            GroundPoint front = new(1.5, 5.05), end = new(2.95, 5 - Half);
            WallPlan plan = TempleArchitecture.PlanWalls(sources, Origin, null, null, new[] { front, end });
            foreach (GroundPoint p in new[] { front, end })
                if (Drawn(plan, p, .1)) throw new Exception($"Stone reaches the walkable hex at {p.X:F2},{p.Z:F2}.");
            WallRun run = plan.Runs.Single();
            if (run.Start.Z > 5 - Half || run.End.X > 2.95 - TempleArchitecture.ClearMargin + 1e-9 || run.Start.X != 0) throw new Exception("Line not moved off or trimmed.");
            if (TempleArchitecture.PlanWalls(sources, Origin).Runs.Single().Start.Z != 5 - Half) throw new Exception("Line moved without a walkable hex.");
            // A walkable hex on the line itself with another just in front: moving cannot clear both, so the line opens.
            GroundPoint on = new(1.5, 5 - Half - .02), ahead = new(1.5, 5.25);
            WallPlan opened = TempleArchitecture.PlanWalls(sources, Origin, null, null, new[] { on, ahead });
            if (opened.Runs.Length != 2 || Drawn(opened, on, .1) || Drawn(opened, ahead, .1) || !Drawn(opened, new GroundPoint(.5, 5 - Half), 0))
                throw new Exception("Line did not open around the walkable hex on it.");
        });
        check("temple kit plan is deterministic and ignores invalid hexes", () =>
        {
            var sources = new[] { Wall(Tile(80, 130), X(0, .6, 5)), Wall(Tile(81, 130), X(.6, 1.2, 5)), Wall(Tile(90, 120), Z(0, 2, 3)), Wall(-1, X(0, 1, 9)) };
            WallPlan a = TempleArchitecture.PlanWalls(sources, Origin), b = TempleArchitecture.PlanWalls(sources.Reverse(), Origin);
            string Key(WallPlan p) => string.Join(";", p.Pieces.Select(x => $"{x.Module}:{x.Origin.X:F6},{x.Origin.Z:F6}:{x.Direction.X},{x.Direction.Z}:{x.Length:F6}:{x.Vines}")
                .OrderBy(s => s, StringComparer.Ordinal));
            if (Key(a) != Key(b)) throw new Exception("Plan depends on input order.");
            if (a.Pieces.Any(p => p.Tiles.Contains(-1)) || TempleArchitecture.PlanWalls(Array.Empty<WallSource>(), Origin).Pieces.Length != 0) throw new Exception("Invalid or empty input produced stone.");
        });
    }
}
