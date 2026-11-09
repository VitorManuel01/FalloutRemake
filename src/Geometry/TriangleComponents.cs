using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

/// <summary>Indices into the original triangle sequence, not new object or asset identities.</summary>
public sealed record TriangleComponent(IReadOnlyList<int> TriangleIndices, int BoundaryEdges, int NonManifoldEdges);

/// <summary>Exact-position, undirected-edge connectivity. No welding tolerance, mesh repair or solid certification.</summary>
public static class TriangleComponents
{
    public static IReadOnlyList<TriangleComponent> Split(IReadOnlyList<SightPoint> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (faces.Count % 3 != 0) throw new ArgumentException("Triangle vertices must come in triples.", nameof(faces));
        var snapshot = faces.ToArray();
        int count = snapshot.Length / 3;
        var parents = Enumerable.Range(0, count).ToArray();
        var positions = new Dictionary<SightPoint, int>();
        var edges = new Dictionary<(int, int), (int Owner, int Incidence)>();
        int Find(int value)
        {
            while (parents[value] != value) { parents[value] = parents[parents[value]]; value = parents[value]; }
            return value;
        }
        int Vertex(SightPoint p)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z))
                throw new ArgumentException("Nonfinite triangle vertex.", nameof(faces));
            if (!positions.TryGetValue(p, out int id)) { id = positions.Count; positions.Add(p, id); }
            return id;
        }
        for (int triangle = 0; triangle < count; triangle++)
        {
            int a = Vertex(snapshot[triangle * 3]), b = Vertex(snapshot[triangle * 3 + 1]), c = Vertex(snapshot[triangle * 3 + 2]);
            if (a == b || b == c || c == a) throw new ArgumentException("Repeated-position triangle edge.", nameof(faces));
            foreach (var (first, second) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = first < second ? (first, second) : (second, first);
                if (!edges.TryGetValue(key, out var edge)) edges.Add(key, (triangle, 1));
                else
                {
                    parents[Find(triangle)] = Find(edge.Owner);
                    edges[key] = (edge.Owner, edge.Incidence + 1);
                }
            }
        }
        var boundary = new int[count]; var nonManifold = new int[count];
        foreach (var edge in edges.Values)
        {
            int root = Find(edge.Owner);
            if (edge.Incidence == 1) boundary[root]++;
            if (edge.Incidence > 2) nonManifold[root]++;
        }
        var result = Enumerable.Range(0, count).GroupBy(Find)
            .Select(group => new TriangleComponent(Array.AsReadOnly(group.ToArray()), boundary[group.Key], nonManifold[group.Key]))
            .OrderByDescending(component => component.TriangleIndices.Count).ThenBy(component => component.TriangleIndices[0]).ToArray();
        return Array.AsReadOnly(result);
    }
}
