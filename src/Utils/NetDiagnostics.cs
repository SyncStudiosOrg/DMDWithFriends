using System;
using System.Reflection;
using System.Text;
using Death.Run.Core.Systems;
using DMDWithFriends.Patches;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public static class NetDiagnostics
    {
        private static float _timer;
        private static long _lastNear;
        private static long _lastXNear;
        private static long _lastWalk;
        private static long _lastCull;
        private static long _lastApply;
        private const float IntervalSeconds = 5f;

        private static int _frames;
        private static float _elapsed;

        public static void Tick(MultiplayerManager mp, float unscaledDeltaTime)
        {
            if (mp == null) return;

            _frames++;
            _timer += unscaledDeltaTime;
            if (_timer < IntervalSeconds) return;
            _elapsed = _timer;
            _timer = 0f;

            ReportPerf();

            if (!mp.IsInSession) return;

            var sb = new StringBuilder("[Diag] ");
            sb.Append(mp.IsHost ? "HOST" : "GUEST");
            sb.Append(" id=").Append(mp.MyPlayerId);
            sb.Append(" players=").Append(mp.PeerCount + 1)
              .Append('/').Append(mp.LobbySize);
            sb.Append(" rtt=").Append(mp.LastRttMs >= 0 ? $"{mp.LastRttMs:0}ms" : "--");

            sb.Append(" | scope=").Append(mp.Hub != null ? mp.Hub.Scope.ToString() : "?");
            sb.Append(" avatars=").Append(mp.Hub != null ? mp.Hub.AvatarCount : 0);
            sb.Append(" registry=").Append(PlayerRegistry.RemoteCount);

            sb.Append(" | insideRun=").Append(RunSystems.IsInsideRun);

            sb.Append(" | aiCtx=").Append(AiTargetContext.PushCount);
            sb.Append(" swaps=").Append(AiTargetContext.Swaps);
            sb.Append(" switched=").Append(AiTargetContext.Switched);
            sb.Append(" fields=").Append(AiTargetContext.FieldsResolved ? "ok" : "MISSING");

            sb.Append(" sep=").Append(DescribeSeparation(mp));
            sb.Append(" hp=").Append(DescribeHealth(mp));

            if (!mp.IsHost)
            {
                sb.Append(" blocked=").Append(Patches.DamageAuthorityGate.BlockedPlayer)
                  .Append('/').Append(Patches.DamageAuthorityGate.BlockedMonster);
            }

            Debug.Log(sb.ToString());
            if (mp.Pickups != null)
            {
                var pickups = mp.Pickups;
                Debug.Log($"[Diag3] epoch={mp.RunEpoch} loadouts={mp.Loadouts?.SnapshotCount ?? 0} " +
                          $"buildsReady={mp.AllBuildsReady} pickups={pickups.LiveCount} pending={pickups.PendingClaims} " +
                          $"spawns={pickups.SpawnsSent}s/{pickups.SpawnsApplied}a awards={pickups.AwardsApplied}");
            }

            var prog = mp.Progression;
            var stat = mp.Statuses;
            if (prog != null || stat != null)
            {
                var p2 = new StringBuilder("[Diag2] ");
                p2.Append(mp.IsHost ? "HOST" : "GUEST");

                if (prog != null)
                {
                    p2.Append(" xpSent=").Append(prog.XpSent)
                      .Append(" xpApplied=").Append(prog.XpApplied)
                      .Append(" boons=").Append(prog.BoonsSent).Append("s/")
                      .Append(prog.BoonsApplied).Append("a/")
                      .Append(prog.BoonsFailed).Append('f')
                      .Append(" xpFields=").Append(ProgressionSync.FieldsResolved ? "ok" : "MISSING");
                }

                if (stat != null)
                {
                    p2.Append(" | status=").Append(stat.Sent).Append("s/")
                      .Append(stat.Applied).Append("a/")
                      .Append(stat.Failed).Append('f');
                }

                p2.Append(" | lvl=").Append(DescribeLevels(mp));
                p2.Append(" statSep=").Append(DescribeStatSeparation(mp));

                if (mp.IsHost)
                {
                    p2.Append(" spawns=").Append(Patches.SpawnDistribution.TowardLocal)
                      .Append('/').Append(Patches.SpawnDistribution.TowardPeer);
                }

                var ts = mp.Time_;
                if (ts != null)
                {
                    p2.Append(" | clock=");
                    if (mp.IsHost) p2.Append("sent:").Append(ts.Sent);
                    else p2.Append("drift:").Append(ts.LastDrift.ToString("0.00"))
                           .Append("s fixes:").Append(ts.Corrections);
                }

                p2.Append(" cap=").Append(SpawnLimitScaler.AppliedLimit > 0
                    ? SpawnLimitScaler.AppliedLimit.ToString()
                    : "default");
                Debug.Log(p2.ToString());
            }
        }

        private static string DescribeStatSeparation(MultiplayerManager mp)
        {
            try
            {
                var avatar = mp.Hub?.Remote;
                if (avatar == null || !Death.Run.Behaviours.Player.Exists) return "--";

                var localEntity = Death.Run.Behaviours.Player.Instance?.Entity;
                var remoteEntity = avatar.GetComponent<Death.Run.Core.Entity>();
                if (localEntity == null || remoteEntity == null) return "--";

                bool distinct = !ReferenceEquals(localEntity.StatHierarchy,
                                                 remoteEntity.StatHierarchy);
                return distinct ? "ok" : "SHARED";
            }
            catch (Exception)
            {
                return "err";
            }
        }

        private static string DescribeLevels(MultiplayerManager mp)
        {
            try
            {
                string local = "-";
                if (Death.Run.Behaviours.Player.Exists)
                {
                    var lp = Death.Run.Behaviours.Player.Instance;
                    if (lp != null && lp.XpTracker != null) local = lp.XpTracker.CurLevel.ToString();
                }

                string remote = "-";
                var avatar = mp.Hub?.Remote;
                if (avatar != null)
                {
                    var t = avatar.GetComponent<Death.Run.Behaviours.Entities.Behaviour_XpTracker>();
                    if (t != null) remote = t.CurLevel.ToString();
                }

                return $"{local}/{remote}";
            }
            catch (Exception)
            {
                return "err";
            }
        }

        private static string DescribeHealth(MultiplayerManager mp)
        {
            try
            {
                string local = "-";
                if (Death.Run.Behaviours.Player.Exists)
                {
                    var lp = Death.Run.Behaviours.Player.Instance;
                    if (lp != null && lp.Unit != null)
                        local = (lp.Unit.HealthPercent * 100f).ToString("0");
                }

                string remote = "-";
                var avatar = mp.Hub?.Remote;
                if (avatar != null)
                {
                    var unit = avatar.GetComponent<Death.Run.Behaviours.Entities.Behaviour_Unit>();
                    if (unit != null) remote = (unit.HealthPercent * 100f).ToString("0");
                }

                return $"{local}%/{remote}%";
            }
            catch (Exception)
            {
                return "err";
            }
        }

        private static string DescribeSeparation(MultiplayerManager mp)
        {
            try
            {
                var remote = mp.Hub?.Remote;
                if (remote == null || !Death.Run.Behaviours.Player.Exists) return "--";

                var local = Death.Run.Behaviours.Player.Instance;
                if (local == null || local.Entity == null) return "--";

                var remoteEntity = remote.GetComponent<Death.Run.Core.Entity>();
                if (remoteEntity == null) return "--";

                float d = Vector2.Distance(local.Entity.Position, remoteEntity.Position);
                return d.ToString("0.0");
            }
            catch (Exception)
            {
                return "err";
            }
        }


        private static void ReportPerf()
        {
            if (!RunSystems.IsInsideRun) return;

            long applies = Patches.StatModifier_Apply_Counter.Calls;
            long near = Patches.EntityQueryBuffers.NearestCalls;
            long xnear = Patches.EntityQueryBuffers.XNearestCalls;
            long walk = Patches.AnimatorWriteStats.WalkSkipped;
            long cull = Patches.AnimatorWriteStats.CullSkipped;

            int monsters = Death.Run.Core.Entities.EntityManager.Monsters.Count;

            float secs = Mathf.Max(_elapsed, 0.001f);
            float fps = _frames / secs;

            float unitFrames = Mathf.Max((monsters + 1) * fps, 1f);

            Debug.Log(
                $"[Perf] monsters={monsters}" +
                $" statApply/s={Mathf.RoundToInt((applies - _lastApply) / secs)}" +
                $" (={(applies - _lastApply) / secs / unitFrames:0.0}/unit/frame)" +
                $" queries/s={Mathf.RoundToInt((near - _lastNear) / secs)}" +
                $"/{Mathf.RoundToInt((xnear - _lastXNear) / secs)}" +
                $" animSkip/s={Mathf.RoundToInt((walk - _lastWalk) / secs)}" +
                $"/{Mathf.RoundToInt((cull - _lastCull) / secs)}" +
                $" fps={fps:0}");

            _frames = 0;

            _lastApply = applies;
            _lastNear = near;
            _lastXNear = xnear;
            _lastWalk = walk;
            _lastCull = cull;
        }

        public static void VerifyPatchTargets(Action<string> logInfo, Action<string> logError)
        {
            Check<Death.Run.Behaviours.AI.Controller_Ai>("UpdateTargetEntity", logInfo, logError);
            Check<Death.Run.Behaviours.AI.Controller_Ai>("TrySetTargetToPlayer", logInfo, logError);
            Check<Death.Run.Behaviours.AI.Controller_Ai>("GetActionInternal", logInfo, logError);
            Check<Death.Run.Behaviours.AI.Controller_Ai>("FixedUpdate", logInfo, logError);

            CheckField(typeof(Death.Run.Behaviours.Player), "gPlayer", logInfo, logError);
            CheckField(typeof(Death.Run.Behaviours.Player), "gTransform", logInfo, logError);
            CheckField(typeof(Death.Run.Behaviours.Entities.Behaviour_Unit), "_health", logInfo, logError);
            CheckField(typeof(Death.Run.Behaviours.Entities.Behaviour_XpTracker), "_xp", logInfo, logError);
            CheckField(typeof(Death.Run.Behaviours.Entities.Behaviour_XpTracker), "_maxLevel", logInfo, logError);
            CheckField(typeof(Death.Run.Systems.Spawning.System_MonsterManager), "_globalSpawnLimit", logInfo, logError);
            CheckField(typeof(Death.Run.Systems.Spawning.System_MonsterManager), "_maxSpawnPerFrame", logInfo, logError);

            Check<Death.Run.Behaviours.Entities.Behaviour_Unit>("TakeDamage", logInfo, logError);
            Check<Death.Run.Systems.Spawning.System_MonsterManager>("SpawnMonsterImmediateImpl", logInfo, logError);
            Check<Death.Run.Systems.Spawning.System_MonsterManager>("CleanupEnemiesOutsideBounds", logInfo, logError);
            Check<Death.Run.Systems.Facade_Run>("Begin", logInfo, logError);
            Check<Death.App.GameState_Run>("get_RngSeed", logInfo, logError);
            Check<Death.Game>("Pause", logInfo, logError);
            Check<Death.Game>("Resume", logInfo, logError);
            Check<Death.Game>("ResetResume", logInfo, logError);
            Check<Death.Game>("ExitToMainMenu", logInfo, logError);
            Check<Death.Run.Behaviours.Objects.Gold>("SetPosition", logInfo, logError);
            Check<Death.Run.Behaviours.Objects.ItemPickUp>("Init", logInfo, logError);
            Check<Death.Run.Behaviours.Objects.PowerUp>("Consume", logInfo, logError);
            Check<Death.Run.Behaviours.Objects.Interactable>("Interact", logInfo, logError);
            Check<Death.Run.Systems.System_TalentPointDropper>("DropTalentPoints", logInfo, logError);
            Check<Death.Run.Systems.System_XpDropper>("SpawnChest", logInfo, logError);
            Check<Death.Run.Core.Talents.TalentManager>("OnTalentsChanged", logInfo, logError);
            Check<Death.Run.Core.Gifts.GiftManager>("get_CurseDodgeChance", logInfo, logError);
        }

        private static void CheckField(Type type, string fieldName, Action<string> logInfo, Action<string> logError)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
                                     | BindingFlags.Instance | BindingFlags.Static;
            FieldInfo f = type.GetField(fieldName, flags);
            if (f == null) logError($"MISSING field on installed build: {type.Name}.{fieldName}");
            else logInfo($"  ok field {type.Name}.{fieldName} ({f.FieldType.Name})");
        }

        private static void Check<T>(string methodName, Action<string> logInfo, Action<string> logError)
            => Check(typeof(T), methodName, logInfo, logError);

        private static void Check(Type type, string methodName, Action<string> logInfo, Action<string> logError)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
                                     | BindingFlags.Instance | BindingFlags.Static;

            MethodInfo[] found = Array.FindAll(type.GetMethods(flags), m => m.Name == methodName);

            if (found.Length == 0)
            {
                logError($"MISSING on installed build: {type.Name}::{methodName} " +
                         "-- patch cannot bind (decompiled reference may be out of date).");
                return;
            }

            foreach (MethodInfo m in found)
            {
                var ps = m.GetParameters();
                var names = new string[ps.Length];
                for (int i = 0; i < ps.Length; i++) names[i] = $"{ps[i].ParameterType.Name} {ps[i].Name}";
                logInfo($"  ok {type.Name}::{methodName}({string.Join(", ", names)})");
            }
        }
    }
}
