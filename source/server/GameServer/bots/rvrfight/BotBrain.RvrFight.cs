using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// Owner 2026-12-17/18: the brain's side of the RvR fight module (<see cref="RvrFightMode"/>, <see cref="RvrFightTactics"/>).
    /// The ordinary brain calls it from the aggro turn (the escape of casters and healers), FindProtectionTarget (the tank's
    /// protection pick), AttackMostWanted (the tank's assist) and MaintainTankPeel (Guard and Intercept).
    /// </summary>
    public partial class BotBrain
    {
        private long _nextRvrPeelLogTick, _nextRvrGuardLogTick, _nextRvrInterceptLogTick;
        private long _nextRvrEscape, _rvrEscapeUntil, _rvrEscapeHoldUntil, _nextRvrEscapeLog, _nextRvrEscapeHoldLog, _nextRvrEscapeHealLog;
        private readonly Queue<long> _rvrEscapes = new();
        private bool _rvrEscapeSprint;
        private long _nextRvrFlank, _rvrFlankUntil, _nextRvrFlankLog;
        private long _nextRvrPositionalStyleLog, _nextPvePositionalStyleLog;
        private int _rvrPositionalStyles, _pvePositionalStyles;
        private long _nextRvrIncSpread, _rvrIncSpreadUntil;

        /// <summary>A caster is stepping aside at the start of an inc: the RvR controller does not stop that walk.</summary>
        public bool RvrSpreading => GameLoop.GameLoopTime < _rvrIncSpreadUntil && Body?.IsMoving == true;

        /// <summary>
        /// Owner 2026-12-18 ("il gruppo quando inizia l'inc non restasse nella linea di intercettazione ma si allargasse un po'"):
        /// at the start of a fight against an enemy character, a caster that keeps its distance (not a healer, which has its
        /// station) with a group member within <see cref="RvrFightMode.IncSpreadCrowdRadius"/> steps sideways across the line
        /// from the enemy to the group, to the side its place in the group gives. Once per fight
        /// (<see cref="RvrFightMode.IncSpreadIntervalMilliseconds"/>). True while the step is walked.
        /// </summary>
        private bool TryRvrIncSpread()
        {
            if (RvrSpreading)
            {
                // Owner 2026-12-18: mezz and root come before the step: an enemy within the control range ends it at once.
                if (!EnemyCharacterWithin(RvrControlRange()))
                    return true;
                _rvrIncSpreadUntil = 0;
                Body.StopMovingOnPath();
                Body.StopMoving();
                return false;
            }
            long now = GameLoop.GameLoopTime;
            if (now < _nextRvrIncSpread || IsHealer || Body.IsCasting || Body.IsMezzed || Body.IsStunned || Body.MaxSpeed <= 0 ||
                Body.Group == null || Body.TargetObject is not GameLiving foe || !foe.IsAlive || !IsEnemyCharacter(foe) ||
                foe.CurrentRegion != Body.CurrentRegion || !Body.IsWithinRadius(foe, RvrFightMode.IncSpreadEnemyReach))
                return false;

            GameLiving[] members = Body.Group.GetMembersInTheGroup()
                .Where(member => member?.IsAlive == true && member.CurrentRegionID == Body.CurrentRegionID &&
                                 Body.IsWithinRadius(member, RvrFightMode.IncSpreadGroupReach))
                .OrderBy(member => member.ObjectID)
                .ToArray();
            // One look per fight: crowded or not, already in range or not, the next look waits for the next fight.
            _nextRvrIncSpread = now + RvrFightMode.IncSpreadIntervalMilliseconds;
            int controlRange = RvrControlRange();
            if (!RvrFightTactics.SpreadsBeforeCastRange(Body.GetDistanceTo(foe), controlRange) ||
                EnemyCharacterWithin(controlRange + RvrFightMode.IncSpreadRangeMargin))
                return false;
            if (!members.Any(member => member != Body && Body.IsWithinRadius(member, RvrFightMode.IncSpreadCrowdRadius)))
                return false;

            Vector2 middle = Vector2.Zero;
            foreach (GameLiving member in members)
                middle += new Vector2(member.X, member.Y);
            middle /= members.Length;
            int side = RvrFightTactics.IncSpreadSide(System.Array.IndexOf(members, Body));
            float distance = RvrFightTactics.EscapeDistance(Util.RandomDouble(), RvrFightMode.IncSpreadMinDistance,
                RvrFightMode.IncSpreadMaxDistance);
            Vector2 point = RvrFightTactics.IncSpreadPoint(new(Body.X, Body.Y), middle, new(foe.X, foe.Y), side, distance);
            Vector3 spot = OnTheFloor(new Vector3(point.X, point.Y, Body.Z));
            if (Vector2.Distance(new(spot.X, spot.Y), point) > RvrFightMode.EscapeFloorTolerance)
                return false;
            StopWalkingToStation();
            Body.StopFollowing();
            BotBody.WalkTo(spot, BotBody.MaxSpeed);
            _rvrIncSpreadUntil = now + RvrFightMode.IncSpreadWalkMilliseconds;
            if (log.IsInfoEnabled)
                log.Info($"RVR_INC_SPREAD bot=\"{Body.Name}\" id={BotBody?.DatabaseID} class=\"{BotBody?.ClassName}\" enemy=\"{foe.Name}\" " +
                         $"enemyDistance={Body.GetDistanceTo(foe)} controlRange={controlRange} side={(side > 0 ? "right" : "left")} step={(int)distance} " +
                         $"to={(int)spot.X},{(int)spot.Y},{(int)spot.Z} region={Body.CurrentRegionID}");
            return true;
        }

        /// <summary>A melee attacker is stepping round its target: the RvR controller does not stop that walk.</summary>
        public bool RvrFlanking => GameLoop.GameLoopTime < _rvrFlankUntil && Body?.IsMoving == true;

        /// <summary>
        /// Owner 2026-12-18 ("stili posizionali"): the aggro turn of a melee attacker (damage role, not fighting at range, not
        /// hidden). When its target fights someone else and stands still, it steps behind it (back styles) or beside it (side
        /// styles only), passing by the near side when it starts in front. The target is an enemy character in RvR, or (owner
        /// 2026-12-19) a monster, epic bosses and dragons included, for any autonomous bot or companion
        /// (<see cref="RvrFightTactics.FlankMode"/>). True while the step is walked.
        /// </summary>
        private bool TryRvrFlankTurn()
        {
            GameBot bot = BotBody;
            if (bot?.CharacterClass == null || !(bot.IsAutonomousWorldBot || bot.IsPlayerLedGroup) || RvrFightMode.KeepsDistance(bot) ||
                BotPartyRoles.For((eCharacterClass)bot.CharacterClass.ID) != BotPartyRole.Damage ||
                PrefersCurrentSpellRange() || Body.ActiveWeaponSlot == eActiveWeaponSlot.Distance || Body.IsStealthed)
                return false;
            if (RvrFlanking)
                return true;
            long now = GameLoop.GameLoopTime;
            if (_rvrFlankUntil != 0)
            {
                _rvrFlankUntil = 0;
                if (Body.TargetObject is GameLiving faced)
                    Body.TurnTo(faced);
            }
            if (now < _nextRvrFlank || Body.IsCasting || Body.IsMezzed || Body.IsStunned || Body.MaxSpeed <= 0 ||
                Body.TargetObject is not GameLiving target || !target.IsAlive || target.CurrentRegion != Body.CurrentRegion)
                return false;
            string mode = FlankMode(bot, target);
            if (mode == null)
                return false;

            double angle = target.GetAngle(Body);
            bool fightsSomeoneElse = target.TargetObject is GameLiving victim && victim != Body;
            bool inMelee = Body.IsWithinRadius(target, Body.MeleeAttackRange + 50);
            if (!RvrFightTactics.NeedsFlank(fightsSomeoneElse, target.IsMoving, inMelee, angle, bot.CanUseBackStyles, bot.CanUseSideStyles))
                return false;
            int offset = RvrFightTactics.FlankHeadingOffset(bot.CanUseBackStyles, angle);
            // Measured from the target's body, not its centre (review 2026-12-19): a dragon's body reach is 320 and some epic
            // bosses have one (BodyReach); 0 for everyone else, so the step stays at FlankDistance.
            Point2D point = target.GetPointFromHeading((ushort)((target.Heading + offset) & 0xFFF),
                RvrFightMode.FlankDistance + DragonCombatGeometry.TargetReach(target));
            Vector3 spot = OnTheFloor(new Vector3(point.X, point.Y, target.Z));
            if (Vector2.Distance(new(spot.X, spot.Y), new(point.X, point.Y)) > RvrFightMode.EscapeFloorTolerance)
            {
                _nextRvrFlank = now + RvrFightMode.FlankIntervalMilliseconds;
                return false;
            }
            // A step to the near side on the way to the back is followed at once by the step to the back.
            _nextRvrFlank = offset == 2048 || !bot.CanUseBackStyles ? now + RvrFightMode.FlankIntervalMilliseconds : now;
            _rvrFlankUntil = now + RvrFightMode.FlankWalkMilliseconds;
            // The melee follow of the attack would steer the bot straight back to the target's front at its next follow tick.
            Body.StopFollowing();
            bot.WalkTo(spot, bot.MaxSpeed);
            if (now >= _nextRvrFlankLog && log.IsInfoEnabled)
            {
                _nextRvrFlankLog = now + RvrFightMode.FlankLogIntervalMilliseconds;
                log.Info($"{(mode == "pve" ? "PVE" : "RVR")}_FLANK bot=\"{Body.Name}\" id={BotBody?.DatabaseID} class=\"{BotBody?.ClassName}\" target=\"{target.Name}\" " +
                         $"targetOn=\"{(target.TargetObject as GameLiving)?.Name}\" angle={(int)angle} to={(offset == 2048 ? "back" : "side")} " +
                         $"region={Body.CurrentRegionID}");
            }
            return true;
        }

        /// <summary>
        /// Owner 2026-12-19: a positional style of this bot landed (StyleProcessor.ExecuteStyle, on the bot's own attack). On an
        /// enemy character in RvR it is counted and logged as RVR_POSITIONAL_STYLE, on a monster (PvE or frontier) as
        /// PVE_POSITIONAL_STYLE, each at most once every <see cref="RvrFightMode.PositionalStyleLogIntervalMilliseconds"/>, with
        /// the count since its last line.
        /// </summary>
        public void OnRvrPositionalStyle(GameLiving target, DOL.GS.Styles.Style style)
        {
            GameBot bot = BotBody;
            if (bot == null || target == null || style == null)
                return;
            // Owner 2026-12-19: a positional style on a monster is counted apart, as PVE_POSITIONAL_STYLE.
            string mode = FlankMode(bot, target);
            if (mode == null)
                return;
            bool pve = mode == "pve";
            int count = pve ? ++_pvePositionalStyles : ++_rvrPositionalStyles;
            long now = GameLoop.GameLoopTime;
            if (now < (pve ? _nextPvePositionalStyleLog : _nextRvrPositionalStyleLog) || !log.IsInfoEnabled)
                return;
            if (pve)
                _nextPvePositionalStyleLog = now + RvrFightMode.PositionalStyleLogIntervalMilliseconds;
            else
                _nextRvrPositionalStyleLog = now + RvrFightMode.PositionalStyleLogIntervalMilliseconds;
            log.Info($"{(pve ? "PVE" : "RVR")}_POSITIONAL_STYLE bot=\"{Body.Name}\" id={bot.DatabaseID} class=\"{bot.ClassName}\" style=\"{style.Name}\" " +
                     $"position={RvrFightTactics.PositionName(style.OpeningRequirementValue)} target=\"{target.Name}\" " +
                     $"targetMoving={target.IsMoving} angle={(int)target.GetAngle(Body)} count={count} " +
                     $"region={Body.CurrentRegionID}");
            if (pve)
                _pvePositionalStyles = 0;
            else
                _rvrPositionalStyles = 0;
        }

        /// <summary>"rvr", "pve" or null: whom this bot steps round and how its positional styles are logged (FlankMode).</summary>
        private static string FlankMode(GameBot bot, GameLiving target) =>
            RvrFightTactics.FlankMode(RvrFightMode.Applies(bot), bot.IsAutonomousWorldBot || bot.IsPlayerLedGroup,
                IsEnemyCharacter(target), IsMonster(target));

        /// <summary>A monster: a non-player character that is not a bot and not someone's pet (epic bosses and guards included).</summary>
        private static bool IsMonster(GameLiving living) =>
            living is GameNPC npc && npc is not GameBot && npc.Brain is not IControlledBrain;

        /// <summary>A caster or healer is walking its escape: the RvR controller does not stop that walk.</summary>
        public bool RvrEscaping => GameLoop.GameLoopTime < _rvrEscapeUntil && Body?.IsMoving == true;

        /// <summary>
        /// The aggro turn of a caster or healer in RvR (asked right after the boss fight module): an enemy on it in melee makes it
        /// step away, in a random direction within 90 degrees of straight away from the enemy. True when the turn is used; false leaves it
        /// to the ordinary rules (and to them during a hold, after too many escapes).
        /// </summary>
        private bool TryRvrFightTurn()
        {
            GameBot bot = BotBody;
            if (bot == null || !RvrFightMode.Applies(bot) || !RvrFightMode.KeepsDistance(bot))
                return false;
            if (RvrEscaping)
            {
                // Owner 2026-12-18: a healer stops its escape to heal an emergency of its group (instant only while an enemy is on it).
                TryRvrEmergencyHeal(RvrMeleeOnMe(), walking: true);
                return true;
            }
            long now = GameLoop.GameLoopTime;
            if (now < _nextRvrEscape || now < _rvrEscapeHoldUntil || Body.IsCasting || Body.IsMezzed || Body.IsStunned ||
                Body.MaxSpeed <= 0 || !RvrFightTactics.EscapesFromMelee(Body.Group?.MemberCount ?? 0) ||
                RvrMeleeOnMe() is not GameLiving enemy)
                return TryRvrIncSpread();
            // Owner 2026-12-18: an emergency of its group first; the escape waits for the next turn.
            if (TryRvrEmergencyHeal(enemy, walking: false))
                return true;

            while (_rvrEscapes.Count > 0 && now - _rvrEscapes.Peek() > RvrFightMode.EscapeWindowMilliseconds)
                _rvrEscapes.Dequeue();
            if (RvrFightTactics.StartsEscapeHold(_rvrEscapes.Count))
            {
                _rvrEscapes.Clear();
                _rvrEscapeHoldUntil = now + RvrFightMode.EscapeHoldMilliseconds;
                LogRvrEscape("hold", ref _nextRvrEscapeHoldLog, enemy, Vector3.Zero);
                return false;
            }

            Vector2 me = new(Body.X, Body.Y), foe = new(enemy.X, enemy.Y);
            Vector2 straight = RvrFightTactics.AwayPoint(me, foe);
            // Owner 2026-12-18 ("eliminiamo la fuga verso il tank, lasciamo solo la fuga normale ma in una direzione casuale nei
            // 180 gradi opposti a da dove arriva l'attaccante"): each escape turns at random within 90 degrees of straight away
            // and stretches at random; a random spot with no navmesh floor near it falls back to the straight spot.
            double turn = RvrFightTactics.EscapeTurn(Util.RandomDouble(), RvrFightMode.EscapeAwayMaxTurnDegrees);
            float distance = RvrFightTactics.EscapeDistance(Util.RandomDouble(), RvrFightMode.EscapeAwayMinDistance, RvrFightMode.EscapeAwayMaxDistance);
            Vector2 turned = RvrFightTactics.TurnedAwayPoint(me, foe, turn, distance);
            Vector3 spot = OnTheFloor(new Vector3(turned.X, turned.Y, Body.Z));
            if (Vector2.Distance(new(spot.X, spot.Y), turned) > RvrFightMode.EscapeFloorTolerance)
            {
                spot = OnTheFloor(new Vector3(straight.X, straight.Y, Body.Z));
                turn = 0;
            }
            if (Body.attackComponent?.AttackState == true)
                Body.StopAttack();
            StopWalkingToStation();
            Body.StopFollowing();
            // Owner 2026-12-18 ("uso di sprint nelle fughe"): sprint while endurance allows; EndRvrEscapeSprint stops it.
            if (RvrFightTactics.SprintsOnEscape(Body.EndurancePercent, Util.RandomDouble()) && BotBody.Sprint(true))
                _rvrEscapeSprint = true;
            BotBody.WalkTo(spot, BotBody.MaxSpeed);
            _nextRvrEscape = now + RvrFightMode.EscapeIntervalMilliseconds;
            _rvrEscapeUntil = now + RvrFightMode.EscapeWalkMilliseconds;
            _rvrEscapes.Enqueue(now);
            LogRvrEscape("away", ref _nextRvrEscapeLog, enemy, spot, (int)Math.Round(turn), _rvrEscapeSprint);
            return true;
        }

        /// <summary>
        /// A healer heals when the most hurt member of its group (itself included) is below
        /// <see cref="RvrFightMode.EmergencyHealBelowPercent"/>: walking, it stops first (a step interrupts a cast); with an enemy on
        /// it only an instant heal may go off, as when a healer is hit at its station. True when a heal went off.
        /// </summary>
        private bool TryRvrEmergencyHeal(GameLiving enemy, bool walking)
        {
            if (!IsHealer || !RvrFightTactics.HealsDuringEscape(LowestGroupHealthPercent()))
                return false;
            if (walking)
            {
                _rvrEscapeUntil = 0;
                Body.StopMoving();
            }
            bool healed;
            _healsInstantOnly = enemy != null;
            try { healed = CheckHeals(); }
            finally { _healsInstantOnly = false; }
            if (healed)
                LogRvrEscape("heal", ref _nextRvrEscapeHealLog, enemy, new System.Numerics.Vector3(Body.X, Body.Y, Body.Z));
            return healed;
        }

        /// <summary>
        /// The nearest enemy that targets this bot and is on it in melee (players, bots, monsters; not pets, not mezzed or stunned),
        /// fighting in melee (<see cref="RvrFightTactics.FightsInMelee"/>): not a caster casting from near it, not an archer.
        /// </summary>
        private GameLiving RvrMeleeOnMe()
        {
            GameLiving nearest = null;
            float nearestDistance = float.MaxValue;
            void Consider(GameLiving enemy)
            {
                if (enemy == null || !enemy.IsAlive || enemy.Realm == Body.Realm || enemy.TargetObject != Body ||
                    enemy.IsMezzed || enemy.IsStunned || AutonomousPetTargeting.IsPlayerPet(enemy) ||
                    !RvrFightTactics.FightsInMelee(enemy.attackComponent?.AttackState == true, enemy.IsCasting,
                        enemy.ActiveWeaponSlot == eActiveWeaponSlot.Distance))
                    return;
                float distance = Body.GetDistanceTo(enemy);
                if (RvrFightTactics.IsMeleeContact(distance, enemy.MeleeAttackRange) && distance < nearestDistance)
                {
                    nearest = enemy;
                    nearestDistance = distance;
                }
            }
            foreach (GamePlayer player in Body.GetPlayersInRadius(600))
                Consider(player);
            foreach (GameNPC npc in Body.GetNPCsInRadius(600))
                Consider(npc);
            return nearest;
        }

        private long _nextRvrQuickCastFailLog;

        /// <summary>
        /// A control spell an interruption would stop is cast with Quickcast in RvR (<see cref="RvrQuickCast"/>): asked by the
        /// crowd control of BotBrain.PvpCrowdControl before it skips the spell.
        /// </summary>
        private bool RvrQuickCastsControl(Spell spell) =>
            BotBody is GameBot bot && RvrFightMode.Applies(bot) &&
            RvrFightTactics.UsesQuickCastForControl(spell.CastTime > 0, Body.IsBeingInterrupted, spell.Uninterruptible,
                RvrQuickCast.IsReady(bot), Body.Mana >= 2 * BotBody.PowerCost(spell));

        /// <summary>Arms Quickcast for the control spell, casts it and logs RVR_QUICKCAST_CONTROL; false when the cast did not start.</summary>
        private bool CastRvrQuickControl(Spell spell, System.Func<bool> cast)
        {
            if (Body.attackComponent?.AttackState == true)
                Body.StopAttack();
            RvrQuickCast.Arm(BotBody, spell);
            bool started = cast();
            if (!started)
                RvrQuickCast.Disarm(BotBody);
            long now = GameLoop.GameLoopTime;
            if ((started || now >= _nextRvrQuickCastFailLog) && log.IsInfoEnabled)
            {
                if (!started)
                    _nextRvrQuickCastFailLog = now + RvrFightMode.EscapeLogIntervalMilliseconds;
                log.Info($"RVR_QUICKCAST_CONTROL bot=\"{Body.Name}\" id={BotBody?.DatabaseID} class=\"{BotBody?.ClassName}\" " +
                         $"spell=\"{spell.Name}\" type={spell.SpellType} target=\"{Body.TargetObject?.Name}\" started={started} " +
                         $"mana={Body.Mana} region={Body.CurrentRegionID}");
            }
            return started;
        }

        /// <summary>Owner 2026-12-18: the escape's sprint ends with the escape (walked, stopped for a heal, or cut short).</summary>
        private void EndRvrEscapeSprint()
        {
            if (!_rvrEscapeSprint || RvrEscaping)
                return;
            _rvrEscapeSprint = false;
            BotBody?.Sprint(false);
        }

        private void LogRvrEscape(string action, ref long nextTick, GameLiving enemy, Vector3 spot,
            int turn = 0, bool sprint = false)
        {
            long now = GameLoop.GameLoopTime;
            if (now < nextTick || !log.IsInfoEnabled)
                return;
            nextTick = now + RvrFightMode.EscapeLogIntervalMilliseconds;
            log.Info($"RVR_MELEE_ESCAPE bot=\"{Body.Name}\" id={BotBody?.DatabaseID} class=\"{BotBody?.ClassName}\" action={action} " +
                     $"enemy=\"{enemy?.Name}\" enemyDistance={(enemy != null ? Body.GetDistanceTo(enemy) : -1)} " +
                     $"to={(int)spot.X},{(int)spot.Y},{(int)spot.Z} turn={turn} sprint={sprint} region={Body.CurrentRegionID}");
        }

        /// <summary>The RvR tank rules apply: a tank fighting by the RvR rules.</summary>
        private bool UsesRvrTankRules => IsTankClass && RvrFightMode.Applies(BotBody);

        private static bool IsRvrHealerMember(GameLiving member) =>
            PeelClass(member) is eCharacterClass characterClass && BotPartyRoles.IsHealingClass(characterClass);

        private static bool IsRvrCasterMember(GameLiving member) => member switch
        {
            GameBot { CharacterClass: not null } bot => PrefersSpellRange(bot.CharacterClass, grouped: true),
            GamePlayer { CharacterClass: not null } player => PrefersSpellRange(player.CharacterClass, grouped: true),
            _ => false,
        };

        private static bool IsRvrProtectedMember(GameLiving member) =>
            RvrFightTactics.IsProtectedVictim(member is GamePlayer, IsRvrHealerMember(member), IsRvrCasterMember(member));

        /// <summary>The tank's protection pick in RvR (FindProtectionTarget asks it first).</summary>
        private GameLiving FindRvrProtectionTarget()
        {
            Group group = Body?.Group;
            if (group == null)
                return null;

            HashSet<GameLiving> protectedMembers = group.GetMembersInTheGroup()
                .Where(member => member != Body && member?.IsAlive == true && member.CurrentRegionID == Body.CurrentRegionID &&
                                 Body.IsWithinRadius(member, GROUP_DEFENSE_ASSIST_RADIUS) && IsRvrProtectedMember(member))
                .ToHashSet();
            if (protectedMembers.Count == 0)
                return null;

            GameLiving best = null;
            int bestRank = int.MaxValue, bestPriority = int.MaxValue;
            float bestDistance = float.MaxValue;
            foreach (GameLiving candidate in AggroList.Keys
                         .Concat(Body.GetNPCsInRadius(2600).Cast<GameLiving>())
                         .Concat(Body.GetPlayersInRadius(2600).Cast<GameLiving>())
                         .Distinct())
            {
                if (candidate?.IsAlive != true || AutonomousPetTargeting.IsPlayerPet(candidate) ||
                    candidate.TargetObject is not GameLiving victim || !protectedMembers.Contains(victim) ||
                    !CanAggroTarget(candidate))
                    continue;
                float toTank = Body.GetDistanceTo(candidate);
                int rank = RvrFightTactics.ThreatRank(candidate.GetDistanceTo(victim), candidate.MeleeAttackRange + 50, toTank);
                if (rank == RvrFightTactics.NoThreat)
                    continue;
                int priority = ProtectionPriority(victim is GamePlayer, IsRvrHealerMember(victim), IsRvrCasterMember(victim));
                if (rank < bestRank || rank == bestRank && (priority < bestPriority || priority == bestPriority && toTank < bestDistance))
                {
                    best = candidate;
                    bestRank = rank;
                    bestPriority = priority;
                    bestDistance = toTank;
                }
            }

            if (best != null)
                LogRvrTankProtect("peel", ref _nextRvrPeelLogTick, best.TargetObject as GameLiving, best, $"rank={bestRank}");
            return best;
        }

        /// <summary>The tank's assist in RvR when nobody needs protecting (AttackMostWanted asks it).</summary>
        private GameLiving FindRvrAssistTarget()
        {
            Group group = Body?.Group;
            if (group == null)
                return null;

            var counts = new Dictionary<GameLiving, int>();
            foreach (GameLiving member in group.GetMembersInTheGroup())
            {
                if (member is not GameBot { CharacterClass: not null } attacker || attacker == Body || !attacker.IsAlive ||
                    BotPartyRoles.For((eCharacterClass)attacker.CharacterClass.ID) != BotPartyRole.Damage ||
                    !(attacker.IsAttacking || attacker.InCombat) ||
                    attacker.TargetObject is not GameLiving target || !target.IsAlive || target.Realm == Body.Realm)
                    continue;
                counts[target] = counts.GetValueOrDefault(target) + 1;
            }
            if (counts.Count == 0)
                return null;

            GameLiving[] reachable = counts.Keys
                .Where(target => target.CurrentRegionID == Body.CurrentRegionID && Body.IsWithinRadius(target, RvrFightMode.AssistReach) &&
                                 !AutonomousPetTargeting.IsPlayerPet(target) && CanAggroTarget(target))
                .ToArray();
            GameLiving[] characters = reachable.Where(IsEnemyCharacter).ToArray();
            GameLiving[] others = reachable.Where(target => !IsEnemyCharacter(target)).ToArray();
            RvrFightTactics.AssistPool pool = RvrFightTactics.ChooseAssistPool(characters.Length > 0, others.Length > 0,
                others.Length > 0 && characters.Length == 0 && EnemyCharacterNear());
            GameLiving[] targets = pool switch
            {
                RvrFightTactics.AssistPool.EnemyCharacters => characters,
                RvrFightTactics.AssistPool.Others => others,
                _ => [],
            };
            int index = RvrFightTactics.PickAssistIndex(targets.Select(target => (counts[target], (float)Body.GetDistanceTo(target))).ToArray());
            return index < 0 ? null : targets[index];
        }

        private static bool IsEnemyCharacter(GameLiving living) => living is GamePlayer or GameBot;

        /// <summary>An enemy player or bot the tank could fight is within <see cref="RvrFightMode.AssistReach"/>.</summary>
        private bool EnemyCharacterNear() => EnemyCharacterWithin(RvrFightMode.AssistReach);

        /// <summary>An enemy player or bot this bot could fight is within <paramref name="radius"/>.</summary>
        private bool EnemyCharacterWithin(int radius)
        {
            bool Enemy(GameLiving living) => living != Body && living.IsAlive && living.Realm != Body.Realm &&
                living.ObjectState == GameObject.eObjectState.Active && CanAggroTarget(living);
            ushort reach = (ushort)Math.Clamp(radius, 0, ushort.MaxValue);
            foreach (GamePlayer player in Body.GetPlayersInRadius(reach))
                if (Enemy(player)) return true;
            foreach (GameNPC npc in Body.GetNPCsInRadius(reach))
                if (npc is GameBot bot && Enemy(bot)) return true;
            return false;
        }

        /// <summary>Owner 2026-12-18: the caster's control range, its longest mezz or root (<see cref="RvrFightMode.IncSpreadDefaultCastRange"/> with none).</summary>
        private int RvrControlRange()
        {
            int best = 0;
            if (BotBody?.CrowdControlSpells != null)
                foreach (Spell spell in BotBody.CrowdControlSpells)
                    if (spell != null && spell.Target != eSpellTarget.SELF && spell.Range > 0)
                        best = Math.Max(best, spell.CalculateEffectiveRange(Body));
            return best > 0 ? best : RvrFightMode.IncSpreadDefaultCastRange;
        }

        /// <summary>RvR, for Guard and Intercept: an enemy player, bot or monster in melee reach is attacking this member.</summary>
        private static bool BeingHitInMeleeRvr(GameLiving member)
        {
            bool Hits(GameLiving enemy) => enemy.IsAlive && enemy.Realm != member.Realm && enemy.TargetObject == member &&
                (enemy.IsAttacking || enemy.InCombat) && enemy.IsWithinRadius(member, enemy.MeleeAttackRange + 50);
            foreach (GamePlayer player in member.GetPlayersInRadius(400))
                if (Hits(player)) return true;
            foreach (GameNPC npc in member.GetNPCsInRadius(400))
                if (!AutonomousPetTargeting.IsPlayerPet(npc) && Hits(npc)) return true;
            return false;
        }

        /// <summary>RVR_TANK_PROTECT: each action (peel, guard, intercept) has its own clock, so the frequent peel never hides the others.</summary>
        private void LogRvrTankProtect(string action, ref long nextTick, GameLiving victim, GameLiving enemy, string detail)
        {
            long now = GameLoop.GameLoopTime;
            if (now < nextTick || !log.IsInfoEnabled)
                return;
            nextTick = now + RvrFightMode.TankProtectLogIntervalMilliseconds;
            log.Info($"RVR_TANK_PROTECT tank=\"{Body?.Name}\" id={BotBody?.DatabaseID} action={action} victim=\"{victim?.Name}\" " +
                     $"victimClass={PeelClass(victim)} enemy=\"{enemy?.Name}\" enemyDistance={(victim != null && enemy != null ? enemy.GetDistanceTo(victim) : -1)} " +
                     $"region={Body?.CurrentRegionID} {detail}");
        }
    }
}
