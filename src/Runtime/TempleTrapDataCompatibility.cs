using System;
using System.Security.Cryptography;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// Identifies one audited RPU data set whose spear-trap rules are not implemented. This is a capability refusal,
/// never an alternative accepted by TempleTrapProfile.Audit. Any changed dependency remains unknown.
/// </summary>
public static class TempleTrapDataCompatibility
{
    private const string MapHash = "8c2eedf9d72ccfb0909e6de23d18bea8ae9bb0a456a40936ad4272cd64f6b9b5";
    // Audited 2026-11-07 from the resolved RPU resources, not the DAT container or installation path.
    private static readonly (string Path, string Sha256)[] KnownUnsupportedResources =
    {
        ("maps/arcaves.map", "8c2eedf9d72ccfb0909e6de23d18bea8ae9bb0a456a40936ad4272cd64f6b9b5"),
        ("scripts/scripts.lst", "49cc9c1e23301a88d4cd4f545e8b4cd66c91fb7932866f49069cd18440b6c67b"),
        ("scripts/sprtrp50.int", "3b31c18d0da4b43a8ae9ab1f0097d0b791185d80f411ea15d9e0f4c28d340e1d"),
        ("scripts/sprtrp51.int", "dd02fc6cb24bb225dde5a83912dbceb602124fb11298de55316b88b492dfcd30"),
        ("scripts/sprtrp52.int", "604e7e8873c9ff2dd9fc82ac423ae5f58b4784517bacf4baa1582e7bc63b2541"),
        ("scripts/sprtrp53.int", "0ee9cbd18e34a34716ab79de453d78c21cb091f9f9e829872f7db6bb0170bd22"),
        ("scripts/atsrtrp0.int", "85d8a842b64ab6d3b4d430bb4e19bdbcb2458cba251493cf6adbe529caedb8e1"),
        ("scripts/atsrtrp1.int", "55bc6a9c28f1d4a49568f50166b1313b8d3b778525453074f0de498bf9502f1f"),
        ("scripts/atsrtrp3.int", "236dd39f38b1b8b9ebd15cd3d2461c7c0df0a76b67385fa0e53df41fa6ce2267"),
        ("scripts/atsrtrp4.int", "44a0a0a647aa4732f3a022aff9279982a47a858aeaf4a71d9736b885565752a7"),
        ("scripts/atsrtrp5.int", "a865b150bed5853a1c96314629c9a0079009db98d304f4c6e9faff42d75e3d95"),
        ("scripts/atsrtrp6.int", "7e9c4520fb6ae83eb49697247401c8b30cb3ff420c1f5420b475ddd82e417568"),
        ("scripts/atsrtrp7.int", "71791f17fa46d423b68b789a8c7bf7c88903dd1a3546cbf0b12eb1bf81637996"),
        ("scripts/atsrtrp8.int", "c44d2e50163fce0a3d08a883b1e7587fa3df048459b5724354398eb9a5cb7ee0"),
        ("scripts/atsrtrp9.int", "f53836cb71a44a28f1ab4a078e422e610b0506c89a04ee27c39d245518993df1"),
        ("scripts/atsrtrpa.int", "b503623e42b8a782f121406a4e5f0e7367717a3acd96a428c8ab54c72a3c9a69"),
        ("scripts/atsrtrpb.int", "34342d4d591d173389fc1f2b7c4a0b24bb4008b38c8f0104eacaba540210cad4"),
        ("scripts/atsrtrpe.int", "acb19080a082ed43f83cd0de17fe4c769c215fe74d9b0afdbfb59b87a11abd37"),
        ("scripts/atsrtrp2.int", "8ae0fa9e1fa76ff2cc055583d3c28f390714f34e1d4abed7ec74ddb9ff15fe7b"),
        ("scripts/atsrtrpc.int", "8dad68d8bde9be726fcf51d9e22f1d856d3730f157e53740c40304e50cbd7a84"),
    };

    /// <summary>
    /// True only for the exact known unsupported map, script list and all 18 trap programs. Foreign map identities
    /// return false without reading dependencies; resource I/O failures propagate rather than looking compatible.
    /// </summary>
    public static bool IsKnownUnsupportedRpu(MapDocument map, Func<string, GameResource> read)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(read);
        if (map.Prefix.Header.MapIndex != 3 || map.Source.Size != 548548
            || !string.Equals(map.Source.Path, "maps/arcaves.map", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(map.Source.Sha256, MapHash, StringComparison.OrdinalIgnoreCase)) return false;

        // Re-read and hash the map as well: source metadata alone cannot establish the data set's identity.
        foreach (var (path, sha256) in KnownUnsupportedResources)
        {
            GameResource resource = read(path);
            if (!string.Equals(resource.Path, path, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Convert.ToHexString(SHA256.HashData(resource.Bytes)), sha256,
                    StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}
