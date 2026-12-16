using System;
using System.Collections.Generic;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-16: RAM cache for stable-route candidates. A valid entry answers with no signature or door check;
/// signature and door validation run only at expiry or at the first use after loading an entry from disk.
/// </summary>
public sealed class AutonomousStableCandidateCache<TCandidate>
{
    public sealed record Slot(DateTime ExpiresUtc, string Signature, string[] ZoneState, TCandidate[] Candidates);

    private readonly object _lock = new();
    private readonly Dictionary<(ushort RegionId, eRealm Realm), Slot> _slots = new();

    /// <summary>Tests only: forget all cached regions.</summary>
    public void Clear()
    {
        lock (_lock)
            _slots.Clear();
    }

    public TCandidate[] Get(
        ushort regionId,
        eRealm realm,
        DateTime now,
        TimeSpan lifetime,
        Func<Slot> loadSaved,
        Func<string> signatureOf,
        Func<string[], bool> zonesStillMatch,
        Func<(TCandidate[] Candidates, string[] ZoneState)> rebuild,
        Action<string, string[], TCandidate[]> remember)
    {
        lock (_lock)
        {
            if (!_slots.TryGetValue((regionId, realm), out Slot slot))
            {
                slot = loadSaved?.Invoke();
                if (slot != null)
                {
                    slot = slot with { ExpiresUtc = DateTime.MinValue };
                    _slots[(regionId, realm)] = slot;
                }
            }

            if (slot != null && now < slot.ExpiresUtc)
                return slot.Candidates;

            string signature = signatureOf();
            if (slot != null && slot.Candidates.Length > 0 &&
                string.Equals(slot.Signature, signature, StringComparison.Ordinal) &&
                zonesStillMatch(slot.ZoneState))
            {
                slot = slot with { ExpiresUtc = now + lifetime };
                _slots[(regionId, realm)] = slot;
                return slot.Candidates;
            }

            (TCandidate[] candidates, string[] zoneState) = rebuild();
            candidates ??= Array.Empty<TCandidate>();
            zoneState ??= Array.Empty<string>();
            slot = new Slot(now + lifetime, signature, zoneState, candidates);
            _slots[(regionId, realm)] = slot;
            if (candidates.Length > 0)
                remember?.Invoke(signature, zoneState, candidates);
            return candidates;
        }
    }
}
