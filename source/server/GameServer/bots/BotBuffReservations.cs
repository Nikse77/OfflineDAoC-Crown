using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>Owner 2026-12-14: one in-flight group-wide buff per group and buff family, so two casters of the same group do not cast it together.</summary>
    public sealed class BotGroupBuffClaims
    {
        private readonly object _gate = new();
        private readonly Dictionary<int, (object Caster, long Until)> _claims = new();

        public bool IsReserved(int family, long now)
        {
            lock (_gate)
            {
                PruneLocked(now);
                return _claims.ContainsKey(family);
            }
        }

        public bool TryReserve(object caster, int family, long now, int castTime)
        {
            lock (_gate)
            {
                PruneLocked(now);
                if (_claims.ContainsKey(family)) return false;
                _claims[family] = (caster, now + Math.Clamp((long)castTime + 2000, 2000, 15000));
                return true;
            }
        }

        public void Release(object caster, int family)
        {
            lock (_gate)
                if (_claims.TryGetValue(family, out var claim) && ReferenceEquals(claim.Caster, caster))
                    _claims.Remove(family);
        }

        private void PruneLocked(long now)
        {
            foreach (int family in _claims.Where(entry => entry.Value.Until <= now).Select(entry => entry.Key).ToArray())
                _claims.Remove(family);
        }
    }

    /// <summary>Short, group-local in-flight claims, not permanent buff assignments.</summary>
    public sealed class BotBuffReservations<T> where T : class
    {
        private readonly object _gate = new();
        private readonly Dictionary<(T Target, int Family), (T Caster, long Until)> _claims = new();

        public bool IsReserved(T target, int family, long now)
        {
            lock (_gate)
                return _claims.TryGetValue((target, family), out var claim) && claim.Until > now;
        }

        public bool TryReserve(T caster, T target, int family, long now, int castTime)
        {
            lock (_gate)
            {
                foreach (var key in _claims.Where(entry => entry.Value.Until <= now).Select(entry => entry.Key).ToArray())
                    _claims.Remove(key);
                if (_claims.ContainsKey((target, family))) return false;
                _claims[(target, family)] = (caster, now + Math.Clamp((long)castTime + 2000, 2000, 15000));
                return true;
            }
        }

        public void Release(T caster, T target, int family)
        {
            lock (_gate)
                if (_claims.TryGetValue((target, family), out var claim) && ReferenceEquals(claim.Caster, caster))
                    _claims.Remove((target, family));
        }

        public static T Choose(IEnumerable<T> candidates, Func<T, bool> eligible, Func<int, int> roll = null)
        {
            T result = null;
            int count = 0;
            foreach (T candidate in candidates)
                if (candidate != null && eligible(candidate) && (roll ?? Random.Shared.Next)(++count) == 0)
                    result = candidate;
            return result;
        }
    }
}
