using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DOL.GS.PacketHandler;
using DOL.GS.Styles;

namespace DOL.GS
{
    /// <summary>
    /// Stores the ten persistent style chains of one player and runs one chain at a time.
    /// Only real players use it; bots and their style components are untouched.
    /// The stored values are <see cref="Style.InternalID"/> values, the same IDs the
    /// client receives in the skill list (0x16, subcode 1).
    /// </summary>
    public sealed class PlayerStyleSequence
    {
        public const int MaxSequences = 10;
        public const int MaxStylesPerSequence = 6;
        private const int TimerInterval = 250;
        private const int WaitingTimeout = 5000;

        private readonly GamePlayer _player;
        private readonly List<int>[] _definitions = StyleSequenceCodec.CreateEmpty();

        private List<int> _activeStyleIds;
        private int _activeNumber;
        private int _index;
        private Style _expectedStyle;
        private GameLiving _target;
        private ECSGameTimer _timer;
        private bool _waitingForTarget;
        private long _waitingDeadline;
        private bool _firstStyleAnnounced;

        public PlayerStyleSequence(GamePlayer player)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
        }

        public bool IsActive => _activeStyleIds != null;

        public int ActiveNumber => _activeNumber;

        public void LoadFromDatabase()
        {
            if (_player.DBCharacter == null)
                return;

            List<int>[] loaded = StyleSequenceCodec.Deserialize(_player.DBCharacter.SerializedStyleSequences);

            for (int i = 0; i < _definitions.Length; i++)
            {
                _definitions[i].Clear();
                _definitions[i].AddRange(loaded[i]);
            }
        }

        public bool SaveIntoDatabase()
        {
            if (_player.DBCharacter == null)
                return false;

            string serialized = StyleSequenceCodec.Serialize(_definitions);

            if (string.Equals(_player.DBCharacter.SerializedStyleSequences, serialized, StringComparison.Ordinal))
                return false;

            _player.DBCharacter.SerializedStyleSequences = serialized;
            return true;
        }

        /// <summary>
        /// Defines a sequence by style name. Names are matched without case and may be
        /// partial, but must resolve to exactly one style known by this character.
        /// </summary>
        public bool SetSequence(int number, string styleList, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            if (!StyleSequenceParser.TryParseNames(styleList, out List<string> names, out error))
                return false;

            List<Style> knownStyles = GetKnownStyles();
            List<int> ids = new(names.Count);

            foreach (string name in names)
            {
                if (!StyleSequenceMatcher.TryResolve(knownStyles, name, out Style style, out error))
                    return false;

                ids.Add(style.InternalID);
            }

            _definitions[number - 1].Clear();
            _definitions[number - 1].AddRange(ids);
            PersistChanges();
            return true;
        }

        /// <summary>
        /// Defines a sequence by <see cref="Style.InternalID"/>. Every ID must belong
        /// to a style this character currently knows; otherwise nothing is changed.
        /// </summary>
        public bool SetSequenceById(int number, string idList, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            HashSet<int> knownIds = new(GetKnownStyles().Select(style => style.InternalID));

            if (!StyleSequenceParser.TryParseIds(idList, knownIds, out List<int> ids, out error))
                return false;

            _definitions[number - 1].Clear();
            _definitions[number - 1].AddRange(ids);
            PersistChanges();
            return true;
        }

        public bool ClearSequence(int number, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            _definitions[number - 1].Clear();
            PersistChanges();
            return true;
        }

        public IReadOnlyList<string> DescribeAll()
        {
            List<string> lines = new();
            List<Style> knownStyles = GetKnownStyles();

            for (int i = 0; i < _definitions.Length; i++)
            {
                if (_definitions[i].Count == 0)
                    continue;

                List<string> names = new(_definitions[i].Count);

                foreach (int internalId in _definitions[i])
                {
                    string name = ResolveStyleName(internalId, knownStyles);
                    names.Add(name == $"#{internalId}" ? name : $"{name} ({internalId})");
                }

                lines.Add($"{i + 1}: {string.Join(" > ", names)}");
            }

            return lines;
        }

        public bool Execute(int number, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            if (IsActive)
                StopInternal($"New sequence {number}.");

            List<int> definition = _definitions[number - 1];

            if (definition.Count == 0)
            {
                error = "not defined.";
                return false;
            }

            List<Style> knownStyles = GetKnownStyles();

            foreach (int internalId in definition)
            {
                if (knownStyles.Any(style => style.InternalID == internalId))
                    continue;

                error = $"style '{ResolveStyleName(internalId, knownStyles)}' is no longer known.";
                return false;
            }

            if (!_player.IsAlive)
            {
                error = "you are dead.";
                return false;
            }

            if (_player.IsStunned)
            {
                error = "you are stunned.";
                return false;
            }

            if (_player.IsMezzed)
            {
                error = "you are mesmerized.";
                return false;
            }

            GameLiving target = _player.TargetObject as GameLiving;

            if (!IsValidTarget(target))
            {
                error = "no valid target.";
                return false;
            }

            if (_player.ActiveWeapon == null && _player.ActiveLeftWeapon == null)
            {
                error = "you do not have a weapon.";
                return false;
            }

            Style firstStyle = knownStyles.FirstOrDefault(style => style.InternalID == definition[0]);
            bool reachable = IsTargetReachable(target, firstStyle);

            _activeStyleIds = new List<int>(definition);
            _activeNumber = number;
            _index = 0;
            _expectedStyle = null;
            _target = target;
            _waitingForTarget = false;
            _waitingDeadline = 0;
            _firstStyleAnnounced = false;

            if (!QueueCurrent(out error, waitingForTarget: !reachable))
            {
                StopInternal(null, silent: true);
                error = EnsurePeriod(error);
                return false;
            }

            return true;
        }

        public bool Stop(string reason)
        {
            if (!IsActive)
                return false;

            StopInternal(reason);
            return true;
        }

        public void StopManualStyle(string styleName)
        {
            if (IsActive)
                StopInternal($"Manual style {styleName}.");
        }

        /// <summary>
        /// Called by <see cref="PlayerAttackAction"/> when the queued style can no longer
        /// be paid for. The normal unstyled swing still happens; the sequence stops.
        /// </summary>
        public void OnStyleEnduranceFailure(Style style)
        {
            if (!IsActive || style == null || _expectedStyle == null)
                return;

            if (style.InternalID != _expectedStyle.InternalID)
                return;

            StopInternal("not enough endurance.");
        }

        /// <summary>
        /// Called when the player's style list is cleared (respec, trainer, class change).
        /// The requirement is to stop and name the style that is no longer known.
        /// </summary>
        public void StopForMissingStyle()
        {
            if (!IsActive)
                return;

            string reason = _expectedStyle == null
                ? "Styles were reset."
                : $"Style '{_expectedStyle.Name}' is no longer known.";

            StopInternal(reason);
        }

        public void StopSilently()
        {
            if (IsActive)
                StopInternal(null, silent: true);
        }

        /// <summary>
        /// Sends the exact state line read by the client's SEQ window. Always ten entries.
        /// </summary>
        public void SendSync()
        {
            _player.Out.SendMessage(StyleSequenceCodec.FormatSyncLine(_definitions),
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Called by <see cref="PlayerAttackAction"/> after every melee swing. The style
        /// actually passed to <see cref="AttackComponent.LivingMakeAttack"/> is
        /// <paramref name="usedStyle"/>; the result is in <paramref name="attackData"/>.
        /// </summary>
        public void OnAttackFinalized(Style usedStyle, AttackData attackData)
        {
            if (!IsActive)
                return;

            Style expected = _expectedStyle;

            if (attackData == null)
            {
                StopInternal("The attack produced no result.");
                return;
            }

            if (expected == null || attackData.Style == null ||
                attackData.Style.InternalID != expected.InternalID)
            {
                string actual = attackData.Style?.Name ?? usedStyle?.Name;

                StopInternal(actual == null
                    ? "The style was not executed."
                    : $"Style replaced by {actual}.");
                return;
            }

            if (_player.TargetObject != _target ||
                (attackData.Target != null && _target != null && attackData.Target != _target))
            {
                StopInternal("Target changed.");
                return;
            }

            if (!_player.IsAlive)
            {
                StopInternal("You died.");
                return;
            }

            if (_player.IsStunned)
            {
                StopInternal("You are stunned.");
                return;
            }

            if (_player.IsMezzed)
            {
                StopInternal("You are mesmerized.");
                return;
            }

            eAttackResult result = attackData.AttackResult;
            bool attempted = result is eAttackResult.HitStyle
                or eAttackResult.Missed
                or eAttackResult.Parried
                or eAttackResult.Blocked
                or eAttackResult.Evaded
                or eAttackResult.Fumbled
                or eAttackResult.Bodyguarded
                or eAttackResult.Phaseshift
                or eAttackResult.Grappled;

            if (_index == 0 && !_firstStyleAnnounced)
            {
                if (result is eAttackResult.OutOfRange or eAttackResult.TargetNotVisible)
                {
                    if (_waitingForTarget)
                        return;
                }
                else if (attempted)
                {
                    _waitingForTarget = false;
                    _player.styleComponent.NextCombatStyleTime = GameLoop.GameLoopTime;
                    _firstStyleAnnounced = true;
                    _player.Out.SendMessage($"Seq {_activeNumber}: 1/{_activeStyleIds.Count} {expected.Name}",
                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            if (_waitingForTarget && attempted)
            {
                _waitingForTarget = false;
                _player.styleComponent.NextCombatStyleTime = GameLoop.GameLoopTime;
            }

            if (result != eAttackResult.HitStyle)
            {
                StopInternal($"{expected.Name} {StyleSequenceOutcome.Describe(result)}.");
                return;
            }

            if (_index + 1 >= _activeStyleIds.Count)
            {
                StopInternal(null);
                return;
            }

            if (_target == null || !_target.IsAlive ||
                _target.ObjectState != GameObject.eObjectState.Active)
            {
                StopInternal("Target died.");
                return;
            }

            _index++;

            if (!QueueCurrent(out string error))
                StopInternal(error);
        }

        private bool QueueCurrent(out string error, bool waitingForTarget = false)
        {
            error = null;
            int internalId = _activeStyleIds[_index];
            List<Style> knownStyles = GetKnownStyles();
            Style style = knownStyles.FirstOrDefault(candidate => candidate.InternalID == internalId);

            if (style == null)
            {
                error = $"Style '{ResolveStyleName(internalId, knownStyles)}' is no longer known.";
                return false;
            }

            _expectedStyle = style;

            if (!StyleProcessor.TryToUseStyleForSequence(_player, style, out string queueError))
            {
                error = EnsurePeriod(queueError);
                return false;
            }

            if (_player.styleComponent.NextCombatStyle?.InternalID != style.InternalID ||
                _player.styleComponent.NextCombatBackupStyle != null)
            {
                error = "The style was replaced while being queued.";
                return false;
            }

            if (waitingForTarget)
            {
                _waitingForTarget = true;
                _waitingDeadline = GameLoop.GameLoopTime + WaitingTimeout;
                _firstStyleAnnounced = false;
                // Keep the style alive beyond the timeout so the timer, not the
                // attack component's 250 ms old-style cleanup, reports the timeout.
                _player.styleComponent.NextCombatStyleTime = _waitingDeadline + WaitingTimeout;
                _player.Out.SendMessage($"Seq {_activeNumber}: waiting for target...",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                _waitingForTarget = false;
                _firstStyleAnnounced = true;
                _player.Out.SendMessage($"Seq {_activeNumber}: {_index + 1}/{_activeStyleIds.Count} {style.Name}",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            StartTimer();
            return true;
        }

        private void StartTimer()
        {
            if (_timer == null)
                _timer = new ECSGameTimer(_player, OnTimerTick);

            if (!_timer.IsAlive)
                _timer.Start(TimerInterval);
        }

        private void StopTimer()
        {
            if (_timer?.IsAlive == true)
                _timer.Stop();
        }

        private int OnTimerTick(ECSGameTimer timer)
        {
            if (!IsActive)
                return 0;

            if (_player.ObjectState != GameObject.eObjectState.Active)
            {
                StopInternal(null, silent: true);
                return 0;
            }

            if (!_player.IsAlive)
            {
                StopInternal("You died.");
                return 0;
            }

            if (_player.IsStunned)
            {
                StopInternal("You are stunned.");
                return 0;
            }

            if (_player.IsMezzed)
            {
                StopInternal("You are mesmerized.");
                return 0;
            }

            if (!_player.attackComponent.AttackState)
            {
                StopInternal("Attack mode ended.");
                return 0;
            }

            if (_player.TargetObject != _target)
            {
                StopInternal("Target changed.");
                return 0;
            }

            if (!IsValidTarget(_target))
            {
                StopInternal("Target is no longer valid.");
                return 0;
            }

            if (_player.ActiveWeaponSlot == eActiveWeaponSlot.Distance)
            {
                StopInternal("A ranged weapon is equipped.");
                return 0;
            }

            if (_expectedStyle != null &&
                !GetKnownStyles().Any(style => style.InternalID == _expectedStyle.InternalID))
            {
                StopInternal($"Style '{_expectedStyle.Name}' is no longer known.");
                return 0;
            }

            Style next = _player.styleComponent.NextCombatStyle;

            if (next == null)
            {
                StopInternal("The style was discarded.");
                return 0;
            }

            if (_expectedStyle != null && next.InternalID != _expectedStyle.InternalID)
            {
                StopInternal($"Style changed to {next.Name}.");
                return 0;
            }

            if (_player.styleComponent.NextCombatBackupStyle != null)
            {
                StopInternal("The style was replaced.");
                return 0;
            }

            if (_waitingForTarget)
            {
                if (IsTargetReachable(_target, _expectedStyle))
                {
                    // Keep NextCombatStyleTime in the future until the first style
                    // actually swings, so the attack component cannot discard it.
                    _waitingForTarget = false;
                }
                else if (GameLoop.GameLoopTime >= _waitingDeadline)
                {
                    StopInternal("Target not reached in time.");
                    return 0;
                }
            }

            if (!_waitingForTarget && !_firstStyleAnnounced)
            {
                // Waiting is over but the first swing has not happened yet (slow weapon,
                // casting, target moving). Keep the style alive until it really swings.
                _player.styleComponent.NextCombatStyleTime = GameLoop.GameLoopTime + 2000;
            }

            return TimerInterval;
        }

        private void StopInternal(string reason, bool silent = false)
        {
            if (!IsActive)
                return;

            int number = _activeNumber;
            Style pending = _expectedStyle;

            _activeStyleIds = null;
            _activeNumber = 0;
            _index = 0;
            _expectedStyle = null;
            _target = null;
            _waitingForTarget = false;
            _waitingDeadline = 0;
            _firstStyleAnnounced = false;
            StopTimer();

            if (pending != null &&
                _player.styleComponent.NextCombatStyle?.InternalID == pending.InternalID)
            {
                _player.styleComponent.NextCombatStyle = null;
                _player.styleComponent.NextCombatBackupStyle = null;
            }

            if (silent)
                return;

            if (string.IsNullOrEmpty(reason))
                _player.Out.SendMessage($"Seq {number} complete.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else
                _player.Out.SendMessage($"Seq {number} stopped: {EnsurePeriod(reason)}",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private bool IsValidTarget(GameLiving target)
        {
            if (target == null || !target.IsAlive ||
                target.ObjectState != GameObject.eObjectState.Active)
            {
                return false;
            }

            if (target.CurrentRegionID != _player.CurrentRegionID)
                return false;

            return GameServer.ServerRules.IsAllowedToAttack(_player, target, true);
        }

        private bool IsTargetReachable(GameLiving target, Style style)
        {
            if (target == null || !target.IsAlive ||
                target.ObjectState != GameObject.eObjectState.Active ||
                target.CurrentRegionID != _player.CurrentRegionID)
            {
                return false;
            }

            int attackRange = _player.attackComponent.AttackRange;
            StyleProcInfo styleRange = style?.Procs.FirstOrDefault(proc => proc.Spell.SpellType is eSpellType.StyleRange);

            if (styleRange != null)
                attackRange = (int) styleRange.Spell.Value;

            return _player.IsWithinRadius(target, attackRange) &&
                _player.IsObjectInFront(target, 120) &&
                _player.TargetInView;
        }

        private List<Style> GetKnownStyles()
        {
            // The SEQ window receives IDs from the skill list (GetAllUsableSkills),
            // while execution normally uses the learned styles. Accept both so a style
            // shown by the window is never rejected just because the two caches differ.
            List<Style> styles = new();
            HashSet<int> seen = new();

            foreach (Style style in _player.styleComponent.GetStyleList().Cast<Style>())
                Add(style);

            foreach (Style style in _player.GetAllUsableSkills()
                         .Select(entry => entry.Item1)
                         .OfType<Style>())
            {
                Add(style);
            }

            return styles;

            void Add(Style style)
            {
                if (style != null && seen.Add(style.InternalID))
                    styles.Add(style);
            }
        }

        private string ResolveStyleName(int internalId, IReadOnlyList<Style> knownStyles)
        {
            Style style = knownStyles?.FirstOrDefault(candidate => candidate.InternalID == internalId) ??
                GetKnownStyles().FirstOrDefault(candidate => candidate.InternalID == internalId);

            if (style != null)
                return style.Name;

            Style globalStyle = SkillBase.GetStyleByInternalID(internalId);
            return globalStyle?.Name ?? $"#{internalId}";
        }

        private void PersistChanges()
        {
            if (!SaveIntoDatabase())
                return;

            if (_player.DBCharacter != null && GameServer.Instance != null)
                GameServer.Database.SaveObject(_player.DBCharacter);
        }

        private static bool CheckNumber(int number, out string error)
        {
            if (number < 1 || number > MaxSequences)
            {
                error = $"Sequence number must be between 1 and {MaxSequences}.";
                return false;
            }

            error = null;
            return true;
        }

        private static string EnsurePeriod(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "The style could not be used.";

            text = text.Trim();

            return text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?')
                ? text
                : text + ".";
        }
    }

    /// <summary>
    /// Persists and formats the ten chains. The format is also the client's sync format:
    /// <c>1:12,34;2:;...;10:</c>. Empty sequences are always written explicitly.
    /// </summary>
    public static class StyleSequenceCodec
    {
        public static List<int>[] CreateEmpty()
        {
            List<int>[] result = new List<int>[PlayerStyleSequence.MaxSequences];

            for (int i = 0; i < result.Length; i++)
                result[i] = new List<int>();

            return result;
        }

        public static List<int>[] Deserialize(string serialized)
        {
            List<int>[] result = CreateEmpty();

            if (string.IsNullOrWhiteSpace(serialized))
                return result;

            foreach (string entry in serialized.Split(';',
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int colon = entry.IndexOf(':');

                if (colon <= 0 ||
                    !int.TryParse(entry[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ||
                    number < 1 || number > PlayerStyleSequence.MaxSequences)
                {
                    continue;
                }

                List<int> list = result[number - 1];

                foreach (string raw in entry[(colon + 1)..].Split(',',
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (list.Count >= PlayerStyleSequence.MaxStylesPerSequence)
                        break;

                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int internalId) &&
                        internalId > 0)
                    {
                        list.Add(internalId);
                    }
                }
            }

            return result;
        }

        public static string Serialize(IReadOnlyList<List<int>> sequences)
        {
            StringBuilder builder = new();

            for (int i = 0; i < PlayerStyleSequence.MaxSequences; i++)
            {
                if (i > 0)
                    builder.Append(';');

                builder.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(':');

                if (sequences == null || i >= sequences.Count || sequences[i] == null)
                    continue;

                List<int> list = sequences[i];

                for (int j = 0; j < list.Count && j < PlayerStyleSequence.MaxStylesPerSequence; j++)
                {
                    if (j > 0)
                        builder.Append(',');

                    builder.Append(list[j].ToString(CultureInfo.InvariantCulture));
                }
            }

            return builder.ToString();
        }

        public static string FormatSyncLine(IReadOnlyList<List<int>> sequences) =>
            "@@SEQ " + Serialize(sequences);
    }

    /// <summary>
    /// Parses the comma-separated style names and style IDs accepted by the commands.
    /// </summary>
    public static class StyleSequenceParser
    {
        public static bool TryParseNames(string text, out List<string> names, out string error)
        {
            names = new List<string>();
            error = null;

            string[] parts = Split(text);

            if (parts.Length == 0)
            {
                error = "At least one style is required.";
                return false;
            }

            if (parts.Length > PlayerStyleSequence.MaxStylesPerSequence)
            {
                error = $"A sequence can contain at most {PlayerStyleSequence.MaxStylesPerSequence} styles.";
                return false;
            }

            names.AddRange(parts);
            return true;
        }

        public static bool TryParseIds(string text, ISet<int> knownIds, out List<int> ids, out string error)
        {
            ids = new List<int>();
            error = null;

            string[] parts = Split(text);

            if (parts.Length == 0)
            {
                error = "At least one style ID is required.";
                return false;
            }

            if (parts.Length > PlayerStyleSequence.MaxStylesPerSequence)
            {
                error = $"A sequence can contain at most {PlayerStyleSequence.MaxStylesPerSequence} styles.";
                return false;
            }

            foreach (string part in parts)
            {
                if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int internalId) ||
                    internalId <= 0)
                {
                    error = $"Invalid style ID '{part}'.";
                    ids.Clear();
                    return false;
                }

                ids.Add(internalId);
            }

            List<int> unknown = ids
                .Where(internalId => knownIds == null || !knownIds.Contains(internalId))
                .Distinct()
                .ToList();

            if (unknown.Count > 0)
            {
                error = $"Unknown style ID{(unknown.Count > 1 ? "s" : string.Empty)}: " +
                    string.Join(", ", unknown) + ".";
                ids.Clear();
                return false;
            }

            return true;
        }

        private static string[] Split(string text) =>
            (text ?? string.Empty).Split(',',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Resolves a style name the way the command line does: exact match first, then a
    /// partial match. The result must identify exactly one known style.
    /// </summary>
    public static class StyleSequenceMatcher
    {
        public static bool TryResolve(IEnumerable<Style> knownStyles, string query, out Style style, out string error)
        {
            style = null;
            error = null;
            string text = query?.Trim() ?? string.Empty;

            if (text.Length == 0)
            {
                error = "Specify a style name.";
                return false;
            }

            List<Style> styles = knownStyles?
                .Where(candidate => candidate != null && !string.IsNullOrWhiteSpace(candidate.Name))
                .ToList() ?? new List<Style>();

            List<Style> exact = styles
                .Where(candidate => candidate.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (exact.Count == 1)
            {
                style = exact[0];
                return true;
            }

            if (exact.Count > 1)
            {
                error = CandidateError(text, exact);
                return false;
            }

            List<Style> partial = styles
                .Where(candidate => candidate.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            if (partial.Count == 1)
            {
                style = partial[0];
                return true;
            }

            if (partial.Count == 0)
            {
                error = $"No style matches '{text}'.";
                return false;
            }

            error = CandidateError(text, partial);
            return false;
        }

        private static string CandidateError(string query, IEnumerable<Style> candidates) =>
            $"More than one style matches '{query}': " +
            string.Join(", ", candidates
                .Select(candidate => candidate.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Take(8)) + ".";
    }

    public static class StyleSequenceOutcome
    {
        public static string Describe(eAttackResult result) => result switch
        {
            eAttackResult.Missed => "missed",
            eAttackResult.Parried => "was parried",
            eAttackResult.Blocked => "was blocked",
            eAttackResult.Evaded => "was evaded",
            eAttackResult.Fumbled => "fumbled",
            eAttackResult.HitUnstyled => "was not executed",
            eAttackResult.TargetDead => "could not be executed (target dead)",
            eAttackResult.NoTarget => "could not be executed (no target)",
            eAttackResult.NoValidTarget => "could not be executed (invalid target)",
            eAttackResult.OutOfRange => "was out of range",
            eAttackResult.TargetNotVisible => "could not be executed (target not visible)",
            eAttackResult.NotAllowed_ServerRules => "could not be executed (attack not allowed)",
            eAttackResult.Bodyguarded => "was bodyguarded",
            eAttackResult.Phaseshift => "was phaseshifted",
            eAttackResult.Grappled => "was grappled",
            _ => "could not be executed",
        };
    }
}
