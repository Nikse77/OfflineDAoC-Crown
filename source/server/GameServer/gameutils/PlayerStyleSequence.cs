using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.GS.Styles;

namespace DOL.GS
{
    /// <summary>
    /// One step of a saved sequence: a melee style (bare ID), a spell (p-prefixed ID)
    /// or the sequence backup style (b-prefixed ID, never counted among the six steps).
    /// </summary>
    public readonly record struct StyleSequenceStep(bool IsSpell, int Id, bool IsBackup = false)
    {
        public static StyleSequenceStep Style(int id) => new(false, id);
        public static StyleSequenceStep Spell(int id) => new(true, id);
        public static StyleSequenceStep Backup(int id) => new(false, id, true);

        public override string ToString() =>
            IsSpell ? "p" + Id.ToString(CultureInfo.InvariantCulture)
            : IsBackup ? "b" + Id.ToString(CultureInfo.InvariantCulture)
            : Id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Melee actions only interrupt a sequence that contains at least one weapon style.
    /// A spell-only sequence keeps running through manual styles and attack mode changes.
    /// </summary>
    public static class StyleSequenceRules
    {
        public static bool HasStyle(IReadOnlyList<StyleSequenceStep> steps) =>
            steps != null && steps.Any(step => !step.IsSpell && !step.IsBackup);

        /// <summary>The names used in the stop message for a sequence weapon slot.</summary>
        public static string WeaponLabel(eActiveWeaponSlot slot) => slot switch
        {
            eActiveWeaponSlot.Standard => "one-handed",
            eActiveWeaponSlot.TwoHanded => "two-handed",
            _ => "weapon"
        };

        /// <summary>The token used in the persistent and @@SEQ formats. Only the two melee slots are valid.</summary>
        public static string WeaponToken(eActiveWeaponSlot slot) => slot switch
        {
            eActiveWeaponSlot.Standard => "w0",
            eActiveWeaponSlot.TwoHanded => "w1",
            _ => string.Empty
        };

        public static bool TryParseWeaponToken(string token, out eActiveWeaponSlot? weapon)
        {
            weapon = null;

            if (string.IsNullOrEmpty(token) || token.Length != 2 ||
                (token[0] != 'w' && token[0] != 'W'))
            {
                return false;
            }

            switch (token[1])
            {
                case '0':
                    weapon = eActiveWeaponSlot.Standard;
                    return true;
                case '1':
                    weapon = eActiveWeaponSlot.TwoHanded;
                    return true;
                default:
                    return false;
            }
        }

        public static bool TryGetBackup(IReadOnlyList<StyleSequenceStep> steps, out StyleSequenceStep backup)
        {
            backup = default;

            if (steps == null)
                return false;

            foreach (StyleSequenceStep step in steps)
            {
                if (!step.IsBackup)
                    continue;

                backup = step;
                return true;
            }

            return false;
        }

        public static List<StyleSequenceStep> WithoutBackup(IReadOnlyList<StyleSequenceStep> steps) =>
            steps == null
                ? new List<StyleSequenceStep>()
                : steps.Where(step => !step.IsBackup).ToList();

        /// <summary>
        /// True when the swing was made with the sequence backup because the step style
        /// could not be used. A defended or missed backup swing still counts: the backup
        /// was selected and left, only an unexecuted style (bad prerequisites, endurance,
        /// out of range) does not.
        /// </summary>
        public static bool BackupWasUsed(Style expected, Style backup, Style used, eAttackResult result) =>
            backup != null && used != null &&
            used.InternalID == backup.InternalID &&
            (expected == null || used.InternalID != expected.InternalID) &&
            IsAttempted(result);

        public static bool BackupWasSelected(Style backup, Style used) =>
            backup != null && used != null && used.InternalID == backup.InternalID;

        public static bool IsAttempted(eAttackResult result) =>
            result is eAttackResult.HitStyle
                or eAttackResult.Missed
                or eAttackResult.Parried
                or eAttackResult.Blocked
                or eAttackResult.Evaded
                or eAttackResult.Fumbled
                or eAttackResult.Bodyguarded
                or eAttackResult.Phaseshift
                or eAttackResult.Grappled;

        public static string BackupUsedStopReason(Style expected, Style backup)
        {
            string expectedName = expected?.Name ?? "The style";
            string backupName = backup?.Name ?? "backup";
            return $"{expectedName} not usable, backup {backupName} used.";
        }

        /// <summary>
        /// A non-null style different from the one the sequence queued. A cleared backup is
        /// tolerated: the step simply swings with its main style.
        /// </summary>
        public static bool BackupWasReplaced(Style expected, Style actual) =>
            actual != null && (expected == null || actual.InternalID != expected.InternalID);

        public static bool BackupMatches(Style expected, Style actual) =>
            expected == null ? actual == null : actual != null && actual.InternalID == expected.InternalID;

        public static bool ManualStyleStopsSequence(IReadOnlyList<StyleSequenceStep> steps) => HasStyle(steps);

        public static bool AttackModeStopsSequence(IReadOnlyList<StyleSequenceStep> steps) => HasStyle(steps);
    }

    /// <summary>
    /// Stores the ten persistent style/spell chains of one player and runs one chain at a time.
    /// Only real players use it; bots and their style components are untouched.
    /// Styles store <see cref="Style.InternalID"/>; spells store <see cref="Spell.InternalID"/>,
    /// the same IDs the client receives in the skill list (0x16, subcode 1).
    /// </summary>
    public sealed class PlayerStyleSequence
    {
        public const int MaxSequences = 10;
        public const int MaxStepsPerSequence = 6;
        // Kept for source compatibility with the original style-only code and tests.
        public const int MaxStylesPerSequence = MaxStepsPerSequence;
        private const int TimerInterval = 250;
        private const int WaitingTimeout = 5000;
        private const int SpellStartGraceMilliseconds = 1000;
        private const int StepAdvanceDelayMilliseconds = 100;

        private readonly GamePlayer _player;
        private readonly List<StyleSequenceStep>[] _definitions = StyleSequenceCodec.CreateEmpty();
        private readonly eActiveWeaponSlot?[] _weapons = new eActiveWeaponSlot?[MaxSequences];

        private List<StyleSequenceStep> _activeSteps;
        private bool _switchingWeaponForSequence;
        private int _activeNumber;
        private int _index;
        private Style _expectedStyle;
        private Style _activeBackupStyle;
        private Spell _expectedSpell;
        private SpellLine _expectedSpellLine;
        private GameLiving _target;
        private ECSGameTimer _timer;
        private bool _waitingForTarget;
        private long _waitingDeadline;
        private bool _stepAnnounced;
        private bool _castingSpell;
        private int _pendingSpellId;
        private long _castRequestedTick;
        private bool _castHandlerSeen;
        private bool _spellCastSucceeded;
        private bool _spellWaitForRange;
        private string _spellFailureReason;
        private long _advanceAtTick;
        private bool _spellEventsHooked;

        public PlayerStyleSequence(GamePlayer player)
        {
            _player = player ?? throw new ArgumentNullException(nameof(player));
        }

        public bool IsActive => _activeSteps != null;

        public int ActiveNumber => _activeNumber;

        private bool CurrentStepIsSpell =>
            _activeSteps != null && _index >= 0 && _index < _activeSteps.Count && _activeSteps[_index].IsSpell;

        public void LoadFromDatabase()
        {
            if (_player.DBCharacter == null)
                return;

            List<StyleSequenceStep>[] loaded = StyleSequenceCodec.Deserialize(
                _player.DBCharacter.SerializedStyleSequences, out eActiveWeaponSlot?[] weapons);

            for (int i = 0; i < _definitions.Length; i++)
            {
                _definitions[i].Clear();
                _definitions[i].AddRange(loaded[i]);
                _weapons[i] = weapons[i];
            }
        }

        public bool SaveIntoDatabase()
        {
            if (_player.DBCharacter == null)
                return false;

            string serialized = StyleSequenceCodec.Serialize(_definitions, _weapons);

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
            List<KnownSpell> knownSpells = GetKnownSpells();
            List<StyleSequenceStep> steps = new(names.Count);

            foreach (string name in names)
            {
                if (!StyleSequenceResolver.TryResolve(knownStyles, knownSpells.Select(known => known.Spell),
                        name, out StyleSequenceStep step, out error))
                {
                    return false;
                }

                steps.Add(step);
            }

            bool hasBackup = StyleSequenceRules.TryGetBackup(_definitions[number - 1],
                out StyleSequenceStep backup);
            eActiveWeaponSlot? weapon = _weapons[number - 1];

            _definitions[number - 1].Clear();
            _definitions[number - 1].AddRange(steps);

            // `set` does not name the backup or the weapon: keep the old ones only
            // while the new sequence still contains at least one style step.
            if (hasBackup && StyleSequenceRules.HasStyle(steps))
                _definitions[number - 1].Add(backup);

            _weapons[number - 1] = StyleSequenceRules.HasStyle(steps) ? weapon : null;

            PersistChanges();
            return true;
        }

        /// <summary>
        /// Defines a sequence by <see cref="Style.InternalID"/> (bare) or
        /// <see cref="Spell.InternalID"/> (p-prefixed). Every ID must belong to a style
        /// or spell this character currently knows; otherwise nothing is changed.
        /// </summary>
        public bool SetSequenceById(int number, string idList, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            HashSet<int> knownStyleIds = new(GetKnownStyles().Select(style => style.InternalID));
            HashSet<int> knownSpellIds = new(GetKnownSpells().Select(known => known.Spell.InternalID));

            if (!StyleSequenceParser.TryParseIds(idList, knownStyleIds, knownSpellIds,
                    out List<StyleSequenceStep> steps, out eActiveWeaponSlot? weapon, out error))
            {
                return false;
            }

            _definitions[number - 1].Clear();
            _definitions[number - 1].AddRange(steps);
            _weapons[number - 1] = weapon;
            PersistChanges();
            return true;
        }

        public bool ClearSequence(int number, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            _definitions[number - 1].Clear();
            _weapons[number - 1] = null;
            PersistChanges();
            return true;
        }

        public bool SetBackup(int number, string styleName, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            List<StyleSequenceStep> definition = _definitions[number - 1];
            List<StyleSequenceStep> steps = StyleSequenceRules.WithoutBackup(definition);

            if (steps.Count == 0)
            {
                error = "not defined.";
                return false;
            }

            if (!StyleSequenceRules.HasStyle(steps))
            {
                error = "A backup style requires at least one style step.";
                return false;
            }

            if (!StyleSequenceMatcher.TryResolve(GetKnownStyles(), styleName, out Style style, out error))
                return false;

            definition.RemoveAll(step => step.IsBackup);
            definition.Add(StyleSequenceStep.Backup(style.InternalID));
            PersistChanges();
            return true;
        }

        public bool ClearBackup(int number, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            if (_definitions[number - 1].Count == 0)
            {
                error = "not defined.";
                return false;
            }

            _definitions[number - 1].RemoveAll(step => step.IsBackup);
            PersistChanges();
            return true;
        }

        /// <summary>
        /// Sets or clears the weapon slot a sequence must use. The weapon is only a
        /// preference: it is checked and applied when the sequence starts, never at
        /// every step.
        /// </summary>
        public bool SetWeapon(int number, eActiveWeaponSlot? weapon, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            if (weapon.HasValue &&
                weapon.Value != eActiveWeaponSlot.Standard &&
                weapon.Value != eActiveWeaponSlot.TwoHanded)
            {
                error = "Invalid weapon slot.";
                return false;
            }

            List<StyleSequenceStep> definition = _definitions[number - 1];

            if (definition.Count == 0)
            {
                error = "not defined.";
                return false;
            }

            if (weapon.HasValue && !StyleSequenceRules.HasStyle(definition))
            {
                error = "A weapon requires at least one style step.";
                return false;
            }

            _weapons[number - 1] = weapon;
            PersistChanges();
            return true;
        }

        public IReadOnlyList<string> DescribeAll()
        {
            List<string> lines = new();
            List<Style> knownStyles = GetKnownStyles();
            List<KnownSpell> knownSpells = GetKnownSpells();

            for (int i = 0; i < _definitions.Length; i++)
            {
                if (_definitions[i].Count == 0)
                    continue;

                List<string> names = new(_definitions[i].Count);

                foreach (StyleSequenceStep step in _definitions[i])
                {
                    if (step.IsBackup)
                        continue;

                    if (step.IsSpell)
                    {
                        string spellName = ResolveSpellName(step.Id, knownSpells);
                        names.Add(spellName == $"p{step.Id}" ? spellName : $"{spellName} (p{step.Id})");
                    }
                    else
                    {
                        string styleName = ResolveStyleName(step.Id, knownStyles);
                        names.Add(styleName == $"#{step.Id}" ? styleName : $"{styleName} ({step.Id})");
                    }
                }

                if (names.Count == 0)
                    continue;

                string line = $"{i + 1}: {string.Join(" > ", names)}";

                if (StyleSequenceRules.TryGetBackup(_definitions[i], out StyleSequenceStep backup))
                    line += $"; backup: {ResolveStyleName(backup.Id, knownStyles)} ({backup.Id})";

                if (_weapons[i].HasValue)
                    line += $"; weapon: {StyleSequenceRules.WeaponLabel(_weapons[i].Value)}";

                lines.Add(line);
            }

            return lines;
        }

        public bool Execute(int number, out string error)
        {
            error = null;

            if (!CheckNumber(number, out error))
                return false;

            bool wasCasting = _castingSpell;

            if (IsActive)
                StopInternal($"New sequence {number}.");

            if (wasCasting)
                _player.StopCurrentSpellcast();

            List<StyleSequenceStep> definition = _definitions[number - 1];
            List<StyleSequenceStep> steps = StyleSequenceRules.WithoutBackup(definition);

            if (steps.Count == 0)
            {
                error = "not defined.";
                return false;
            }

            List<Style> knownStyles = GetKnownStyles();
            List<KnownSpell> knownSpells = GetKnownSpells();

            foreach (StyleSequenceStep step in steps)
            {
                if (step.IsSpell)
                {
                    if (FindKnownSpell(knownSpells, step.Id) != null)
                        continue;

                    error = $"spell '{ResolveSpellName(step.Id, knownSpells)}' is no longer known.";
                    return false;
                }

                if (knownStyles.Any(style => style.InternalID == step.Id))
                    continue;

                error = $"style '{ResolveStyleName(step.Id, knownStyles)}' is no longer known.";
                return false;
            }

            bool hasStyle = steps.Any(step => !step.IsSpell);
            Style backupStyle = null;

            if (hasStyle && StyleSequenceRules.TryGetBackup(definition, out StyleSequenceStep backupStep))
            {
                backupStyle = knownStyles.FirstOrDefault(style => style.InternalID == backupStep.Id);

                if (backupStyle == null)
                {
                    error = $"backup style '{ResolveStyleName(backupStep.Id, knownStyles)}' is no longer known.";
                    return false;
                }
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

            eActiveWeaponSlot? weapon = _weapons[number - 1];

            if (weapon.HasValue)
            {
                if (!HasUsableWeapon(weapon.Value))
                {
                    SendMissingWeapon(number, weapon.Value);
                    return false;
                }

                if (_player.ActiveWeaponSlot != weapon.Value)
                {
                    _switchingWeaponForSequence = true;

                    try
                    {
                        _player.SwitchWeapon(weapon.Value);
                    }
                    finally
                    {
                        _switchingWeaponForSequence = false;
                    }
                }

                if (_player.ActiveWeaponSlot != weapon.Value || !HasUsableWeapon(weapon.Value))
                {
                    SendMissingWeapon(number, weapon.Value);
                    return false;
                }
            }

            if (hasStyle && _player.ActiveWeapon == null && _player.ActiveLeftWeapon == null)
            {
                error = "you do not have a weapon.";
                return false;
            }

            _activeSteps = steps;
            _activeBackupStyle = backupStyle;
            _activeNumber = number;
            _index = 0;
            _expectedStyle = null;
            _expectedSpell = null;
            _expectedSpellLine = null;
            _target = null;
            _waitingForTarget = false;
            _waitingDeadline = 0;
            _stepAnnounced = false;
            _castingSpell = false;
            _pendingSpellId = 0;
            _castRequestedTick = 0;
            _castHandlerSeen = false;
            _spellCastSucceeded = false;
            _spellWaitForRange = false;
            _spellFailureReason = null;
            _advanceAtTick = 0;
            AddSpellEventHandlers();

            if (!StartCurrentStep(out error))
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
            if (IsActive && StyleSequenceRules.ManualStyleStopsSequence(_activeSteps))
                StopInternal($"Manual style {styleName}.");
        }

        /// <summary>
        /// A weapon slot change requested by the player. Like a manual style, it
        /// interrupts only sequences that contain at least one melee style. The
        /// switch made by the sequence itself at start-up is excluded.
        /// </summary>
        public void OnWeaponSwitched()
        {
            if (!IsActive || _switchingWeaponForSequence)
                return;

            if (StyleSequenceRules.ManualStyleStopsSequence(_activeSteps))
                StopInternal("Manual weapon change.");
        }

        /// <summary>
        /// A spell the player cast by hand from the quickbar or the skill window.
        /// </summary>
        public void StopManualSpell(string spellName)
        {
            if (IsActive)
                StopInternal($"Manual spell {spellName}.");
        }

        /// <summary>
        /// Called by <see cref="PlayerAttackAction"/> when the queued style can no longer
        /// be paid for. The normal unstyled swing still happens; the sequence stops.
        /// </summary>
        public void OnStyleEnduranceFailure(Style style)
        {
            if (!IsActive || CurrentStepIsSpell || style == null || _expectedStyle == null)
                return;

            if (style.InternalID == _expectedStyle.InternalID ||
                style.InternalID == _activeBackupStyle?.InternalID)
            {
                StopInternal("not enough endurance.");
            }
        }

        /// <summary>
        /// Called when the player's style list is cleared (respec, trainer, class change).
        /// A spell-only sequence is unaffected.
        /// </summary>
        public void StopForMissingStyle()
        {
            if (!IsActive || !_activeSteps.Any(step => !step.IsSpell))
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
            _player.Out.SendMessage(StyleSequenceCodec.FormatSyncLine(_definitions, _weapons),
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Called by <see cref="PlayerAttackAction"/> after every melee swing. The style
        /// actually passed to <see cref="AttackComponent.LivingMakeAttack"/> is
        /// <paramref name="usedStyle"/>; the result is in <paramref name="attackData"/>.
        /// </summary>
        public void OnAttackFinalized(Style usedStyle, AttackData attackData)
        {
            if (!IsActive || CurrentStepIsSpell)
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
                if (expected != null && StyleSequenceRules.BackupWasUsed(expected, _activeBackupStyle,
                        attackData.Style, attackData.AttackResult))
                {
                    StopInternal(StyleSequenceRules.BackupUsedStopReason(expected, _activeBackupStyle));
                    return;
                }

                if (expected != null &&
                    StyleSequenceRules.BackupWasSelected(_activeBackupStyle, attackData.Style))
                {
                    // The backup was selected but could not execute (prerequisites, endurance,
                    // a failed swing): keep today's stop for the step style.
                    StopInternal($"{expected.Name} {StyleSequenceOutcome.Describe(attackData.AttackResult)}.");
                    return;
                }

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

            if (_index == 0 && !_stepAnnounced)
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
                    _stepAnnounced = true;
                    _player.Out.SendMessage($"Seq {_activeNumber}: 1/{_activeSteps.Count} {expected.Name}",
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

            if (_index + 1 >= _activeSteps.Count)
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

            if (!StartCurrentStep(out string error))
                StopInternal(error);
        }

        /// <summary>Starts the current style or spell step. Returns false only when it cannot start.</summary>
        private bool StartCurrentStep(out string error)
        {
            if (_activeSteps == null || _index < 0 || _index >= _activeSteps.Count)
            {
                error = "the sequence ended.";
                return false;
            }

            return _activeSteps[_index].IsSpell
                ? StartSpellCurrent(out error)
                : StartStyleCurrent(out error);
        }

        private bool StartStyleCurrent(out string error)
        {
            error = null;
            int internalId = _activeSteps[_index].Id;
            List<Style> knownStyles = GetKnownStyles();
            Style style = knownStyles.FirstOrDefault(candidate => candidate.InternalID == internalId);

            if (style == null)
            {
                error = $"Style '{ResolveStyleName(internalId, knownStyles)}' is no longer known.";
                return false;
            }

            GameLiving target = _player.TargetObject as GameLiving;

            if (!IsValidTarget(target))
            {
                error = "no valid target.";
                return false;
            }

            _expectedStyle = style;
            _expectedSpell = null;
            _expectedSpellLine = null;
            _target = target;

            bool reachable = IsTargetReachable(target, style);
            return QueueStyleCurrent(style, waitingForTarget: !reachable, out error);
        }

        private bool StartSpellCurrent(out string error)
        {
            error = null;
            int internalId = _activeSteps[_index].Id;
            List<KnownSpell> knownSpells = GetKnownSpells();
            KnownSpell? known = FindKnownSpell(knownSpells, internalId);

            if (known == null)
            {
                error = $"Spell '{ResolveSpellName(internalId, knownSpells)}' is no longer known.";
                return false;
            }

            _expectedStyle = null;
            _expectedSpell = known.Value.Spell;
            _expectedSpellLine = known.Value.Line;
            _target = null;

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

            if (_player.IsSilenced)
            {
                error = "you are silenced.";
                return false;
            }

            if (IsCastingNonFocusSpell())
            {
                error = "you are already casting.";
                return false;
            }

            if (!TryResolveSpellTarget(_expectedSpell, out GameLiving target, out bool requiresTarget, out error))
                return false;

            _target = target;

            if (requiresTarget && !IsValidSpellTarget(_expectedSpell, target))
            {
                error = "no valid target.";
                return false;
            }

            if (requiresTarget && target != _player && !SpellTargetVisible(_expectedSpell, target))
            {
                error = "target not in view.";
                return false;
            }

            if (_expectedSpell.Target is eSpellTarget.AREA)
            {
                if (!_player.GroundTargetInView)
                {
                    error = "target not in view.";
                    return false;
                }
            }

            if (!HasEnoughPower(_expectedSpell, _expectedSpellLine))
            {
                error = "not enough power.";
                return false;
            }

            if (_player.GetSkillDisabledDuration(_expectedSpell) > 0)
            {
                error = "the spell is still in reuse.";
                return false;
            }

            if (!SpellTargetReachable(_expectedSpell, target))
            {
                BeginSpellWaiting(resetDeadline: true);
                return true;
            }

            return StartSpellCast(out error);
        }

        private bool QueueStyleCurrent(Style style, bool waitingForTarget, out string error)
        {
            error = null;
            _expectedSpell = null;
            _expectedSpellLine = null;

            if (!StyleProcessor.TryToUseStyleForSequence(_player, style, _activeBackupStyle,
                    out string queueError))
            {
                error = EnsurePeriod(queueError);
                return false;
            }

            if (_player.styleComponent.NextCombatStyle?.InternalID != style.InternalID ||
                !StyleSequenceRules.BackupMatches(_activeBackupStyle,
                    _player.styleComponent.NextCombatBackupStyle))
            {
                error = "The style was replaced while being queued.";
                return false;
            }

            if (waitingForTarget)
            {
                _waitingForTarget = true;
                _waitingDeadline = GameLoop.GameLoopTime + WaitingTimeout;
                _stepAnnounced = false;
                // Keep the style alive beyond the timeout so the timer, not the
                // attack component's 250 ms old-style cleanup, reports the timeout.
                _player.styleComponent.NextCombatStyleTime = _waitingDeadline + WaitingTimeout;
                _player.Out.SendMessage($"Seq {_activeNumber}: waiting for target...",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else
            {
                _waitingForTarget = false;
                _stepAnnounced = true;
                _player.Out.SendMessage($"Seq {_activeNumber}: {_index + 1}/{_activeSteps.Count} {style.Name}",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            StartTimer();
            return true;
        }

        private bool StartSpellCast(out string error)
        {
            error = null;
            Spell spell = _expectedSpell;
            SpellLine line = _expectedSpellLine;

            if (spell == null || line == null)
            {
                error = "the spell is no longer known.";
                return false;
            }

            if (_player.IsCrowdControlled)
            {
                error = _player.IsStunned ? "you are stunned."
                    : _player.IsMezzed ? "you are mesmerized."
                    : "you cannot cast.";
                return false;
            }

            if (_player.IsSilenced)
            {
                error = "you are silenced.";
                return false;
            }

            if (IsCastingNonFocusSpell())
            {
                error = "you are already casting.";
                return false;
            }

            if (!HasEnoughPower(spell, line))
            {
                error = "not enough power.";
                return false;
            }

            if (_player.GetSkillDisabledDuration(spell) > 0)
            {
                error = "the spell is still in reuse.";
                return false;
            }

            if (!ValidateSpellTarget(spell, out error))
                return false;

            if (!SpellTargetReachable(spell, _target))
            {
                BeginSpellWaiting(resetDeadline: false);
                return true;
            }

            _castingSpell = true;
            _pendingSpellId = spell.ID;
            _castRequestedTick = GameLoop.GameLoopTime;
            _castHandlerSeen = false;
            _spellCastSucceeded = false;
            _spellWaitForRange = false;
            _spellFailureReason = null;

            if (!_player.CastSpell(spell, line))
            {
                _castingSpell = false;
                error = "the spell did not start.";
                return false;
            }

            _waitingForTarget = false;
            _stepAnnounced = true;
            _player.Out.SendMessage($"Seq {_activeNumber}: {_index + 1}/{_activeSteps.Count} {spell.Name}",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
            StartTimer();
            return true;
        }

        private void BeginSpellWaiting(bool resetDeadline)
        {
            if (!_waitingForTarget || resetDeadline)
            {
                _waitingForTarget = true;
                _waitingDeadline = GameLoop.GameLoopTime + WaitingTimeout;
                _stepAnnounced = false;
                _player.Out.SendMessage($"Seq {_activeNumber}: waiting for target...",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            StartTimer();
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

            if (_player.IsSilenced && (CurrentStepIsSpell || _castingSpell))
            {
                StopInternal("You are silenced.");
                return 0;
            }

            if (_castingSpell)
                return ProcessSpellCast();

            if (_advanceAtTick != 0)
            {
                if (GameLoop.GameLoopTime < _advanceAtTick)
                    return TimerInterval;

                SpellHandler currentHandler = _player.castingComponent.SpellHandler as SpellHandler;

                if (CurrentStepIsSpell && currentHandler != null && !currentHandler.Spell.IsFocus)
                {
                    _advanceAtTick = GameLoop.GameLoopTime + StepAdvanceDelayMilliseconds;
                    return TimerInterval;
                }

                _advanceAtTick = 0;

                if (!StartCurrentStep(out string error))
                {
                    StopInternal(error);
                    return 0;
                }

                return TimerInterval;
            }

            return CurrentStepIsSpell ? ProcessSpellStep() : ProcessStyleStep();
        }

        private int ProcessStyleStep()
        {
            if (StyleSequenceRules.AttackModeStopsSequence(_activeSteps) &&
                !_player.attackComponent.AttackState)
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

            if (StyleSequenceRules.BackupWasReplaced(_activeBackupStyle,
                    _player.styleComponent.NextCombatBackupStyle))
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

            if (!_waitingForTarget && !_stepAnnounced)
            {
                // Waiting is over but the first swing has not happened yet (slow weapon,
                // casting, target moving). Keep the style alive until it really swings.
                _player.styleComponent.NextCombatStyleTime = GameLoop.GameLoopTime + 2000;
            }

            return TimerInterval;
        }

        private int ProcessSpellStep()
        {
            if (_expectedSpell == null)
            {
                StopInternal("The spell is no longer known.");
                return 0;
            }

            if (_target != null && _target != _player)
            {
                if (_player.TargetObject != _target)
                {
                    StopInternal("Target changed.");
                    return 0;
                }

                if (!ValidateSpellTarget(_expectedSpell, out string targetError))
                {
                    StopInternal(targetError);
                    return 0;
                }
            }
            else if (_expectedSpell.Target is eSpellTarget.AREA && !_player.GroundTargetInView)
            {
                StopInternal("Target not in view.");
                return 0;
            }

            if (_waitingForTarget)
            {
                if (!SpellTargetReachable(_expectedSpell, _target))
                {
                    if (GameLoop.GameLoopTime >= _waitingDeadline)
                    {
                        StopInternal("Target not reached in time.");
                        return 0;
                    }

                    return TimerInterval;
                }

                _waitingForTarget = false;

                if (!StartSpellCast(out string error))
                {
                    StopInternal(error);
                    return 0;
                }
            }

            return TimerInterval;
        }

        private int ProcessSpellCast()
        {
            if (_target != null && _target != _player && _player.TargetObject != _target)
            {
                _castingSpell = false;
                StopInternal("Target changed.");
                return 0;
            }

            if (_spellCastSucceeded)
            {
                _spellCastSucceeded = false;
                _castingSpell = false;
                AdvanceAfterSpell();
                return TimerInterval;
            }

            if (_spellFailureReason != null)
            {
                string reason = _spellFailureReason;
                _spellFailureReason = null;
                _castingSpell = false;
                StopInternal(reason);
                return 0;
            }

            if (_spellWaitForRange)
            {
                _spellWaitForRange = false;
                _castingSpell = false;
                BeginSpellWaiting(resetDeadline: true);
                return TimerInterval;
            }

            SpellHandler handler = _player.castingComponent.SpellHandler as SpellHandler;

            if (handler != null && handler.Spell.ID == _pendingSpellId)
            {
                _castHandlerSeen = true;

                if (handler.CastState is eCastState.Interrupted or eCastState.Cleanup)
                {
                    _castingSpell = false;
                    StopInternal("The cast was interrupted.");
                    return 0;
                }

                return TimerInterval;
            }

            if (_castHandlerSeen)
            {
                _castingSpell = false;
                StopInternal("The cast was interrupted.");
                return 0;
            }

            if (GameLoop.GameLoopTime - _castRequestedTick > SpellStartGraceMilliseconds)
            {
                _castingSpell = false;
                StopInternal("The spell did not start.");
                return 0;
            }

            return TimerInterval;
        }

        private void AdvanceAfterSpell()
        {
            _expectedSpell = null;
            _expectedSpellLine = null;

            if (_index + 1 >= _activeSteps.Count)
            {
                StopInternal(null);
                return;
            }

            _index++;
            _advanceAtTick = GameLoop.GameLoopTime + StepAdvanceDelayMilliseconds;
        }

        private void StopInternal(string reason, bool silent = false)
        {
            if (!IsActive)
                return;

            int number = _activeNumber;
            Style pending = _expectedStyle;
            Style backup = _activeBackupStyle;

            _activeSteps = null;
            _activeNumber = 0;
            _index = 0;
            _expectedStyle = null;
            _activeBackupStyle = null;
            _expectedSpell = null;
            _expectedSpellLine = null;
            _target = null;
            _waitingForTarget = false;
            _waitingDeadline = 0;
            _stepAnnounced = false;
            _castingSpell = false;
            _pendingSpellId = 0;
            _castRequestedTick = 0;
            _castHandlerSeen = false;
            _spellCastSucceeded = false;
            _spellWaitForRange = false;
            _spellFailureReason = null;
            _advanceAtTick = 0;
            StopTimer();
            RemoveSpellEventHandlers();

            if (pending != null &&
                _player.styleComponent.NextCombatStyle?.InternalID == pending.InternalID)
            {
                _player.styleComponent.NextCombatStyle = null;
                _player.styleComponent.NextCombatBackupStyle = null;
            }
            else if (backup != null &&
                _player.styleComponent.NextCombatBackupStyle?.InternalID == backup.InternalID)
            {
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

        /// <summary>Whether the requested active slot really holds a weapon the player can use.</summary>
        private bool HasUsableWeapon(eActiveWeaponSlot slot)
        {
            if (_player.Inventory == null)
                return false;

            DbInventoryItem item = slot switch
            {
                eActiveWeaponSlot.Standard => _player.Inventory.GetItem(eInventorySlot.RightHandWeapon),
                eActiveWeaponSlot.TwoHanded => _player.Inventory.GetItem(eInventorySlot.TwoHandWeapon),
                _ => null
            };

            if (item == null || item.Template == null ||
                !GlobalConstants.IsWeapon(item.Object_Type) ||
                item.Object_Type == (int) eObjectType.Shield)
            {
                return false;
            }

            // Standard means a one-handed weapon (with or without a shield/left
            // weapon); TwoHanded means a real two-handed weapon, not a one-hander
            // placed in the two-hand slot.
            if (slot == eActiveWeaponSlot.Standard && item.Hand == 1)
                return false;

            if (slot == eActiveWeaponSlot.TwoHanded && item.Hand != 1)
                return false;

            return _player.HasAbilityToUseItem(item.Template);
        }

        private void SendMissingWeapon(int number, eActiveWeaponSlot slot)
        {
            _player.Out.SendMessage(
                $"Seq {number} stopped: no {StyleSequenceRules.WeaponLabel(slot)} weapon equipped.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

        private readonly record struct KnownSpell(Spell Spell, SpellLine Line);

        private List<KnownSpell> GetKnownSpells()
        {
            List<KnownSpell> spells = new();
            HashSet<int> seen = new();

            foreach ((Skill skill, Skill related) in _player.GetAllUsableSkills())
            {
                if (skill is Spell spell && related is SpellLine line)
                    Add(spell, line);
            }

            foreach ((SpellLine line, List<Skill> skills) in _player.GetAllUsableListSpells())
            {
                foreach (Skill skill in skills)
                {
                    if (skill is Spell spell)
                        Add(spell, line);
                }
            }

            return spells;

            void Add(Spell spell, SpellLine line)
            {
                if (spell == null || line == null || spell.InternalID <= 0 || !seen.Add(spell.ID))
                    return;

                spells.Add(new KnownSpell(spell, line));
            }
        }

        private static KnownSpell? FindKnownSpell(IReadOnlyList<KnownSpell> knownSpells, int internalId)
        {
            KnownSpell? best = null;

            foreach (KnownSpell candidate in knownSpells)
            {
                if (candidate.Spell.InternalID != internalId)
                    continue;

                if (best == null ||
                    candidate.Spell.Level > best.Value.Spell.Level ||
                    candidate.Spell.Level == best.Value.Spell.Level && candidate.Spell.ID < best.Value.Spell.ID)
                {
                    best = candidate;
                }
            }

            return best;
        }

        private static string ResolveSpellName(int internalId, IReadOnlyList<KnownSpell> knownSpells)
        {
            KnownSpell? known = FindKnownSpell(knownSpells, internalId);

            if (known.HasValue && !string.IsNullOrWhiteSpace(known.Value.Spell.Name))
                return known.Value.Spell.Name;

            return $"p{internalId}";
        }

        private bool TryResolveSpellTarget(Spell spell, out GameLiving target, out bool requiresTarget, out string error)
        {
            target = null;
            requiresTarget = false;
            error = null;

            if (spell == null)
            {
                error = "the spell is no longer known.";
                return false;
            }

            GameLiving selected = _player.TargetObject as GameLiving;

            switch (spell.Target)
            {
                case eSpellTarget.SELF:
                case eSpellTarget.CONE:
                    target = _player;
                    return true;

                case eSpellTarget.PET:
                case eSpellTarget.CONTROLLED:
                    target = _player.ControlledBrain?.Body as GameLiving ?? selected;
                    requiresTarget = true;

                    if (target == null)
                    {
                        error = "you must cast this spell on a creature you are controlling.";
                        return false;
                    }

                    return true;

                case eSpellTarget.GROUP:
                case eSpellTarget.REALM:
                    if (selected != null && selected != _player && IsFriendlySpellTarget(selected))
                    {
                        target = selected;
                        requiresTarget = true;
                    }
                    else
                    {
                        target = _player;
                    }

                    return true;

                case eSpellTarget.AREA:
                    target = _player;
                    return true;

                case eSpellTarget.ENEMY:
                case eSpellTarget.CORPSE:
                default:
                    target = selected;
                    requiresTarget = true;

                    if (target == null)
                    {
                        error = "no valid target.";
                        return false;
                    }

                    return true;
            }
        }

        private bool IsFriendlySpellTarget(GameLiving target) =>
            target != null && target.IsAlive && target.ObjectState == GameObject.eObjectState.Active &&
            target.CurrentRegionID == _player.CurrentRegionID &&
            GameServer.ServerRules.IsSameRealm(_player, target, true);

        private bool IsValidSpellTarget(Spell spell, GameLiving target)
        {
            if (spell == null || target == null ||
                target.ObjectState != GameObject.eObjectState.Active ||
                target.CurrentRegionID != _player.CurrentRegionID)
            {
                return false;
            }

            switch (spell.Target)
            {
                case eSpellTarget.SELF:
                    return target == _player;

                case eSpellTarget.GROUP:
                case eSpellTarget.REALM:
                    return target == _player || IsFriendlySpellTarget(target);

                case eSpellTarget.ENEMY:
                    return target.IsAlive && GameServer.ServerRules.IsAllowedToAttack(_player, target, true);

                case eSpellTarget.CORPSE:
                    return !target.IsAlive && GameServer.ServerRules.IsSameRealm(_player, target, true);

                case eSpellTarget.PET:
                case eSpellTarget.CONTROLLED:
                    return target is GameNPC npc && npc.Brain is IControlledBrain brain &&
                        (brain.GetLivingOwner() == _player || brain.GetPlayerOwner() == _player);

                case eSpellTarget.AREA:
                    return true;

                default:
                    return target.IsAlive && GameServer.ServerRules.IsSameRealm(_player, target, true);
            }
        }

        private bool SpellTargetVisible(Spell spell, GameLiving target)
        {
            if (spell == null)
                return false;

            if (spell.Target is eSpellTarget.AREA)
                return _player.GroundTargetInView;

            if (!spell.RequiresLosCheck())
                return true;

            if (target == null || target == _player)
                return true;

            return _player.TargetInView;
        }

        private bool SpellTargetReachable(Spell spell, GameLiving target)
        {
            if (spell == null)
                return false;

            if (spell.Target is eSpellTarget.AREA)
            {
                return _player.GroundTargetInView &&
                    _player.IsWithinRadius(_player.GroundTarget, spell.CalculateEffectiveRange(_player));
            }

            if (spell.Range <= 0 || target == null || target == _player)
                return true;

            if (spell.Target is eSpellTarget.SELF or eSpellTarget.GROUP or eSpellTarget.PET or
                eSpellTarget.CONTROLLED or eSpellTarget.CONE)
            {
                return true;
            }

            return _player.IsWithinRadius(target, spell.CalculateEffectiveRange(_player));
        }

        private bool ValidateSpellTarget(Spell spell, out string error)
        {
            error = null;

            if (spell == null)
            {
                error = "the spell is no longer known.";
                return false;
            }

            if (spell.Target is eSpellTarget.AREA)
            {
                if (_player.GroundTarget == null)
                {
                    error = "no valid target.";
                    return false;
                }

                if (!_player.GroundTargetInView)
                {
                    error = "target not in view.";
                    return false;
                }

                return true;
            }

            if (_target == null)
            {
                error = "no valid target.";
                return false;
            }

            if (!IsValidSpellTarget(spell, _target))
            {
                error = "no valid target.";
                return false;
            }

            if (_target != _player && !SpellTargetVisible(spell, _target))
            {
                error = "target not in view.";
                return false;
            }

            return true;
        }

        private bool HasEnoughPower(Spell spell, SpellLine line)
        {
            if (spell == null || line == null)
                return false;

            if (spell.Power == 0)
                return true;

            SpellHandler handler = ScriptMgr.CreateSpellHandler(_player, spell, line) as SpellHandler;

            if (handler == null || handler.CostType is not SpellCostType.Power)
                return true;

            return _player.Mana >= handler.PowerCost(_player);
        }

        private bool IsCastingNonFocusSpell()
        {
            if (!_player.IsCasting)
                return false;

            SpellHandler handler = _player.castingComponent.SpellHandler as SpellHandler;
            return handler?.Spell?.IsFocus != true;
        }

        private void AddSpellEventHandlers()
        {
            if (_spellEventsHooked)
                return;

            GameEventMgr.AddHandler(_player, GameLivingEvent.CastFinished, OnSpellCastFinished);
            GameEventMgr.AddHandler(_player, GameLivingEvent.CastFailed, OnSpellCastFailed);
            _spellEventsHooked = true;
        }

        private void RemoveSpellEventHandlers()
        {
            if (!_spellEventsHooked)
                return;

            GameEventMgr.RemoveHandler(_player, GameLivingEvent.CastFinished, OnSpellCastFinished);
            GameEventMgr.RemoveHandler(_player, GameLivingEvent.CastFailed, OnSpellCastFailed);
            _spellEventsHooked = false;
        }

        private void OnSpellCastFinished(DOLEvent e, object sender, EventArgs args)
        {
            if (!IsActive || !_castingSpell || args is not CastingEventArgs cast)
                return;

            if (cast.SpellHandler?.Caster != _player || cast.SpellHandler.Spell?.ID != _pendingSpellId)
                return;

            _spellCastSucceeded = true;
        }

        private void OnSpellCastFailed(DOLEvent e, object sender, EventArgs args)
        {
            if (!IsActive || !_castingSpell || args is not CastFailedEventArgs failed)
                return;

            if (failed.SpellHandler?.Caster != _player || failed.SpellHandler.Spell?.ID != _pendingSpellId)
                return;

            switch (failed.Reason)
            {
                case CastFailedEventArgs.Reasons.TargetTooFarAway:
                    _spellWaitForRange = true;
                    break;
                case CastFailedEventArgs.Reasons.TargetNotInView:
                    _spellFailureReason = "Target not in view.";
                    break;
                case CastFailedEventArgs.Reasons.NotEnoughPower:
                    _spellFailureReason = "not enough power.";
                    break;
                case CastFailedEventArgs.Reasons.CrowdControlled:
                    _spellFailureReason = "you cannot cast.";
                    break;
                case CastFailedEventArgs.Reasons.AlreadyCasting:
                    _spellFailureReason = "you are already casting.";
                    break;
            }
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
    /// <c>1:12,34,b56,w0;2:;...;10:</c>. Empty sequences are always written explicitly;
    /// the optional backup style comes first and the optional weapon token is written last.
    /// </summary>
    public static class StyleSequenceCodec
    {
        public static List<StyleSequenceStep>[] CreateEmpty()
        {
            List<StyleSequenceStep>[] result = new List<StyleSequenceStep>[PlayerStyleSequence.MaxSequences];

            for (int i = 0; i < result.Length; i++)
                result[i] = new List<StyleSequenceStep>();

            return result;
        }

        public static List<StyleSequenceStep>[] Deserialize(string serialized) =>
            Deserialize(serialized, out _);

        public static List<StyleSequenceStep>[] Deserialize(string serialized, out eActiveWeaponSlot?[] weapons)
        {
            List<StyleSequenceStep>[] result = CreateEmpty();
            weapons = new eActiveWeaponSlot?[PlayerStyleSequence.MaxSequences];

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

                List<StyleSequenceStep> list = result[number - 1];
                StyleSequenceStep? backup = null;
                eActiveWeaponSlot? weapon = null;
                bool hasStyle = false;
                int stepCount = 0;

                foreach (string raw in entry[(colon + 1)..].Split(',',
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    bool isSpell = raw.StartsWith("p", StringComparison.OrdinalIgnoreCase);
                    bool isBackup = !isSpell && raw.StartsWith("b", StringComparison.OrdinalIgnoreCase);
                    bool isWeapon = !isSpell && !isBackup && raw.StartsWith("w", StringComparison.OrdinalIgnoreCase);
                    string numberText = isSpell || isBackup || isWeapon ? raw[1..] : raw;

                    if (isWeapon)
                    {
                        if (weapon == null && StyleSequenceRules.TryParseWeaponToken(raw, out eActiveWeaponSlot? parsed))
                            weapon = parsed;

                        continue;
                    }

                    if (!int.TryParse(numberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int internalId) ||
                        internalId <= 0 || internalId > ushort.MaxValue)
                    {
                        continue;
                    }

                    if (isBackup)
                    {
                        if (backup == null)
                            backup = StyleSequenceStep.Backup(internalId);

                        continue;
                    }

                    if (stepCount >= PlayerStyleSequence.MaxStepsPerSequence)
                        continue;

                    list.Add(isSpell ? StyleSequenceStep.Spell(internalId) : StyleSequenceStep.Style(internalId));
                    stepCount++;

                    if (!isSpell)
                        hasStyle = true;
                }

                // The backup and the weapon are always stored last, even if they
                // appeared inside the entry. Both are ignored without a style step.
                if (weapon.HasValue && hasStyle)
                    weapons[number - 1] = weapon;

                if (backup != null && hasStyle)
                    list.Add(backup.Value);
            }

            return result;
        }

        public static string Serialize(IReadOnlyList<List<StyleSequenceStep>> sequences) =>
            Serialize(sequences, null);

        public static string Serialize(IReadOnlyList<List<StyleSequenceStep>> sequences,
            IReadOnlyList<eActiveWeaponSlot?> weapons)
        {
            StringBuilder builder = new();

            for (int i = 0; i < PlayerStyleSequence.MaxSequences; i++)
            {
                if (i > 0)
                    builder.Append(';');

                builder.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(':');

                if (sequences == null || i >= sequences.Count || sequences[i] == null)
                    continue;

                List<StyleSequenceStep> list = sequences[i];
                int stepCount = 0;
                bool wroteStyle = false;
                bool wrotePart = false;

                for (int j = 0; j < list.Count && stepCount < PlayerStyleSequence.MaxStepsPerSequence; j++)
                {
                    if (list[j].IsBackup)
                        continue;

                    if (wrotePart)
                        builder.Append(',');

                    builder.Append(list[j].ToString());
                    stepCount++;
                    wrotePart = true;

                    if (!list[j].IsSpell)
                        wroteStyle = true;
                }

                // The server always writes the backup before the weapon token.
                if (wroteStyle && StyleSequenceRules.TryGetBackup(list, out StyleSequenceStep backup))
                {
                    if (wrotePart)
                        builder.Append(',');

                    builder.Append(backup.ToString());
                    wrotePart = true;
                }

                if (wroteStyle && weapons != null && i < weapons.Count && weapons[i].HasValue)
                {
                    string token = StyleSequenceRules.WeaponToken(weapons[i].Value);

                    if (token.Length > 0)
                    {
                        if (wrotePart)
                            builder.Append(',');

                        builder.Append(token);
                    }
                }
            }

            return builder.ToString();
        }

        public static string FormatSyncLine(IReadOnlyList<List<StyleSequenceStep>> sequences) =>
            "@@SEQ " + Serialize(sequences);

        public static string FormatSyncLine(IReadOnlyList<List<StyleSequenceStep>> sequences,
            IReadOnlyList<eActiveWeaponSlot?> weapons) =>
            "@@SEQ " + Serialize(sequences, weapons);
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
                error = "At least one style or spell is required.";
                return false;
            }

            if (parts.Length > PlayerStyleSequence.MaxStepsPerSequence)
            {
                error = $"A sequence can contain at most {PlayerStyleSequence.MaxStepsPerSequence} steps (styles and spells).";
                return false;
            }

            names.AddRange(parts);
            return true;
        }

        public static bool TryParseIds(string text, ISet<int> knownStyleIds, ISet<int> knownSpellIds,
            out List<StyleSequenceStep> steps, out string error) =>
            TryParseIds(text, knownStyleIds, knownSpellIds, out steps, out _, out error);

        public static bool TryParseIds(string text, ISet<int> knownStyleIds, ISet<int> knownSpellIds,
            out List<StyleSequenceStep> steps, out eActiveWeaponSlot? weapon, out string error)
        {
            steps = new List<StyleSequenceStep>();
            weapon = null;
            error = null;

            string[] parts = Split(text);

            if (parts.Length == 0)
            {
                error = "At least one style or spell ID is required.";
                return false;
            }

            List<int> unknownStyles = new();
            List<int> unknownSpells = new();
            List<int> unknownBackups = new();
            StyleSequenceStep? backup = null;
            bool hasStyle = false;
            int stepCount = 0;

            foreach (string part in parts)
            {
                bool isSpell = part.StartsWith("p", StringComparison.OrdinalIgnoreCase);
                bool isBackup = !isSpell && part.StartsWith("b", StringComparison.OrdinalIgnoreCase);
                bool isWeapon = !isSpell && !isBackup && part.StartsWith("w", StringComparison.OrdinalIgnoreCase);
                string numberText = isSpell || isBackup || isWeapon ? part[1..] : part;

                if (isWeapon)
                {
                    if (!StyleSequenceRules.TryParseWeaponToken(part, out eActiveWeaponSlot? parsed))
                    {
                        error = $"Invalid weapon token '{part}'.";
                        steps.Clear();
                        return false;
                    }

                    if (weapon.HasValue)
                    {
                        error = "A sequence can contain at most one weapon.";
                        steps.Clear();
                        return false;
                    }

                    weapon = parsed;
                    continue;
                }

                if (!int.TryParse(numberText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int internalId) ||
                    internalId <= 0 || internalId > ushort.MaxValue)
                {
                    error = isSpell
                        ? $"Invalid spell ID '{part}'."
                        : isBackup
                            ? $"Invalid backup style ID '{part}'."
                            : $"Invalid style ID '{part}'.";
                    steps.Clear();
                    return false;
                }

                if (isBackup)
                {
                    if (backup != null)
                    {
                        error = "A sequence can contain at most one backup style.";
                        steps.Clear();
                        return false;
                    }

                    if (knownStyleIds == null || !knownStyleIds.Contains(internalId))
                        unknownBackups.Add(internalId);

                    backup = StyleSequenceStep.Backup(internalId);
                    continue;
                }

                stepCount++;

                if (isSpell)
                {
                    if (knownSpellIds == null || !knownSpellIds.Contains(internalId))
                        unknownSpells.Add(internalId);

                    steps.Add(StyleSequenceStep.Spell(internalId));
                }
                else
                {
                    hasStyle = true;

                    if (knownStyleIds == null || !knownStyleIds.Contains(internalId))
                        unknownStyles.Add(internalId);

                    steps.Add(StyleSequenceStep.Style(internalId));
                }
            }

            if (stepCount > PlayerStyleSequence.MaxStepsPerSequence)
            {
                error = $"A sequence can contain at most {PlayerStyleSequence.MaxStepsPerSequence} steps (styles and spells).";
                steps.Clear();
                return false;
            }

            if (unknownStyles.Count > 0 || unknownSpells.Count > 0 || unknownBackups.Count > 0)
            {
                List<string> messages = new();

                if (unknownStyles.Count > 0)
                {
                    messages.Add($"Unknown style ID{(unknownStyles.Count > 1 ? "s" : string.Empty)}: " +
                        string.Join(", ", unknownStyles.Distinct()) + ".");
                }

                if (unknownSpells.Count > 0)
                {
                    messages.Add($"Unknown spell ID{(unknownSpells.Count > 1 ? "s" : string.Empty)}: " +
                        string.Join(", ", unknownSpells.Distinct().Select(id => "p" + id)) + ".");
                }

                if (unknownBackups.Count > 0)
                {
                    messages.Add($"Unknown backup style ID{(unknownBackups.Count > 1 ? "s" : string.Empty)}: " +
                        string.Join(", ", unknownBackups.Distinct()) + ".");
                }

                error = string.Join(" ", messages);
                steps.Clear();
                return false;
            }

            if (backup != null && !hasStyle)
            {
                error = "A backup style requires at least one style step.";
                steps.Clear();
                return false;
            }

            if (weapon.HasValue && !hasStyle)
            {
                error = "A weapon requires at least one style step.";
                steps.Clear();
                return false;
            }

            if (backup != null)
                steps.Add(backup.Value);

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

    /// <summary>
    /// Resolves a spell name the way the command line does: exact match first, then a
    /// partial match. Ranks of the same name resolve to the highest one the player has.
    /// </summary>
    public static class StyleSequenceSpellMatcher
    {
        public static bool TryResolve(IEnumerable<Spell> knownSpells, string query, out Spell spell, out string error)
        {
            spell = null;
            error = null;
            string text = query?.Trim() ?? string.Empty;

            if (text.Length == 0)
            {
                error = "Specify a style or spell name.";
                return false;
            }

            List<Spell> spells = knownSpells?
                .Where(candidate => candidate != null && !string.IsNullOrWhiteSpace(candidate.Name))
                .ToList() ?? new List<Spell>();

            List<Spell> exact = spells
                .Where(candidate => candidate.Name.Equals(text, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (exact.Count > 0)
            {
                spell = ChooseHighest(exact);
                return true;
            }

            List<Spell> partial = spells
                .Where(candidate => candidate.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            if (partial.Count == 0)
            {
                error = $"No style or spell matches '{text}'.";
                return false;
            }

            List<string> names = partial
                .Select(candidate => candidate.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (names.Count == 1)
            {
                spell = ChooseHighest(partial);
                return true;
            }

            error = $"More than one spell matches '{text}': " +
                string.Join(", ", names
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .Take(8)) + ".";
            return false;
        }

        private static Spell ChooseHighest(IEnumerable<Spell> spells) =>
            spells.OrderByDescending(candidate => candidate.Level)
                .ThenBy(candidate => candidate.ID)
                .First();
    }

    /// <summary>
    /// Style names win when a style matches the query; a spell is considered only when
    /// no style matches at all.
    /// </summary>
    public static class StyleSequenceResolver
    {
        public static bool TryResolve(IEnumerable<Style> knownStyles, IEnumerable<Spell> knownSpells,
            string query, out StyleSequenceStep step, out string error)
        {
            step = default;
            error = null;

            if (StyleSequenceMatcher.TryResolve(knownStyles, query, out Style style, out string styleError))
            {
                step = StyleSequenceStep.Style(style.InternalID);
                return true;
            }

            if (!styleError.StartsWith("No style matches", StringComparison.Ordinal))
            {
                error = styleError;
                return false;
            }

            if (!StyleSequenceSpellMatcher.TryResolve(knownSpells, query, out Spell spell, out error))
                return false;

            step = StyleSequenceStep.Spell(spell.InternalID);
            return true;
        }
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
