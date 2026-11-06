using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed partial class ItemTransferSession
{
    // Granted misc items have their own checkpoint receipt. They still participate in ordinary chest custody.
    private sealed record Grant(string OwnerKey, MapObject Source, Prototype Prototype, int Quantity);
    private readonly Dictionary<string, Grant> _grants = new(StringComparer.Ordinal);

    internal bool HasElderGrant(string ownerKey, string capsKey, string flaskKey) => _grants.Count == 2
        && GrantMatches(ownerKey, capsKey, ArroyoElderQuestProfile.ElderCapsAmount)
        && GrantMatches(ownerKey, flaskKey, ArroyoElderQuestProfile.FlaskQuantity);

    private bool GrantMatches(string ownerKey, string key, int quantity) =>
        _grants.TryGetValue(key, out var grant) && grant.OwnerKey == ownerKey && grant.Quantity == quantity
        && _taken.GetValueOrDefault(key) == new TakenItem(ownerKey, key, quantity)
        && !_uses.Values.Any(u => u.ItemKey == key) && !_consumed.ContainsKey(key) && !_ground.Any(g => g.ItemKey == key);

    internal void GrantElderItems(string ownerKey, MapObject caps, MapObject flask, Prototype capsPrototype, Prototype flaskPrototype)
    {
        // The caller validates quest/source fingerprints and weight before entering this atomic mutation.
        if (_grants.Count != 0 || _taken.ContainsKey(caps.Key) || _taken.ContainsKey(flask.Key) || caps.Key == flask.Key
            || !_owners.TryGetValue(ownerKey, out var owner)
            || !owner.Inventory.Any(e => e.Object == caps && e.Quantity == ArroyoElderQuestProfile.ElderCapsAmount)
            || caps.Header.Pid != ArroyoElderQuestProfile.CapsPid || flask.Header.Pid != ArroyoElderQuestProfile.FlaskPid
            || flask.Offset != -1 || !flask.Key.StartsWith("grant:elder:", StringComparison.Ordinal))
            throw new InvalidDataException("Elder item grant source is unavailable or already allocated.");
        var grants = new[] {
            new Grant(ownerKey, caps, capsPrototype, ArroyoElderQuestProfile.ElderCapsAmount),
            new Grant(ownerKey, flask, flaskPrototype, ArroyoElderQuestProfile.FlaskQuantity) };
        foreach (Grant grant in grants)
        {
            _grants.Add(grant.Source.Key, grant);
            _taken.Add(grant.Source.Key, new(ownerKey, grant.Source.Key, grant.Quantity));
        }
        Revision++;
    }
}
