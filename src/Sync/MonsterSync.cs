using System.Collections.Generic;
using Death.Run.Behaviours.AI;
using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using Death.Run.Core.Entities;
using Death.Run.Core.Systems;
using Death.Run.Behaviours.Players;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class MonsterSync
    {
        private const int EntriesPerPacket = 78;

        private readonly MultiplayerManager _mp;

        private readonly HashSet<int> _broadcast = new HashSet<int>();
        private readonly List<int> _departed = new List<int>();

        private readonly Dictionary<int, Behaviour_Monster> _mirrored =
            new Dictionary<int, Behaviour_Monster>();

        private readonly struct PendingSpawn
        {
            public readonly int HostId;
            public readonly string Code;
            public readonly Vector2 Position;

            public PendingSpawn(int hostId, string code, Vector2 position)
            {
                HostId = hostId;
                Code = code;
                Position = position;
            }
        }

        private readonly List<PendingSpawn> _pending = new List<PendingSpawn>();

        private readonly Dictionary<int, Vector2> _lastPos = new Dictionary<int, Vector2>();


        private float _sendTimer;

        private readonly HashSet<int> _live = new HashSet<int>();
        private NetWriter? _posWriter;

        private float _statTimer;
        private int _spawnsSent, _spawnsRecv, _spawnsFailed, _posPacketsSent, _posPacketsRecv, _posApplied, _posOrphaned;
        private int _damageSent, _damageRecv, _damageOrphaned;
        private int _deathsSent, _deathsRecv;
        private int _teamChangesSent, _teamChangesRecv;
        private bool _runReadySent;

        public MonsterSync(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public void Reset()
        {
            _broadcast.Clear();
            _departed.Clear();
            _mirrored.Clear();
            _pending.Clear();
            _lastPos.Clear();
            _sendTimer = 0f;
            _runReadySent = false;
            _spawnsSent = _spawnsRecv = _spawnsFailed = 0;
            _posPacketsSent = _posPacketsRecv = _posApplied = _posOrphaned = 0;
            _damageSent = _damageRecv = _damageOrphaned = 0;
            _deathsSent = _deathsRecv = 0;
            _teamChangesSent = _teamChangesRecv = 0;
        }

        public void OnRunBegin()
        {
            Reset();

            Debug.Log($"[MonsterSync] Run begin. host={_mp.IsHost} session={_mp.IsInSession} " +
                      $"peer={_mp.HasPeer} insideRun={RunSystems.IsInsideRun} " +
                      $"spawner={(RunSystems.MonsterSpawner != null ? "ok" : "NULL")}");

            _runReadySent = !_mp.IsHost;
        }

        public void HandleRunReady()
        {
            if (!_mp.IsHost) return;

            _broadcast.Clear();

            IReadOnlyList<Entity> monsters = EntityManager.Monsters;
            int sent = 0;
            for (int i = 0; i < monsters.Count; i++)
            {
                Entity e = monsters[i];
                if (e == null) continue;

                string code = e.MonsterCode;
                if (string.IsNullOrEmpty(code)) continue;

                BroadcastSpawn(e, code);
                sent++;
            }

            Debug.Log($"[MonsterSync] RunReady from guest -- resynced {sent} live monsters " +
                      $"(EntityManager.Monsters={monsters.Count})");
        }

        public void BroadcastSpawn(Entity entity, string monsterCode)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer)
            {
                if (_spawnsSent == 0 && _mp.IsInSession)
                {
                    Debug.Log($"[MonsterSync] Not broadcasting spawn: host={_mp.IsHost} " +
                              $"peer={_mp.HasPeer}");
                }
                return;
            }

            if (entity == null || string.IsNullOrEmpty(monsterCode))
            {
                Debug.LogWarning($"[MonsterSync] Spawn ignored: entity={(entity != null)} " +
                                 $"code='{monsterCode}'");
                return;
            }

            var writer = new NetWriter(NetMessageType.MonsterSpawn, 48);
            writer.WriteInt(entity.InstanceId);
            writer.WriteString(monsterCode);
            writer.WriteFloat(entity.Position.x);
            writer.WriteFloat(entity.Position.y);

            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            _broadcast.Add(entity.InstanceId);
            _spawnsSent++;

            if (_spawnsSent <= 5)
            {
                Debug.Log($"[MonsterSync] -> spawn #{_spawnsSent} id={entity.InstanceId} " +
                          $"'{monsterCode}' at {entity.Position}");
            }
        }

        public void BroadcastDamage(Entity target, float preReductionAmount, int optionFlags, bool lethal)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (target == null) return;
            if (!_broadcast.Contains(target.InstanceId)) return;

            var writer = new NetWriter(NetMessageType.MonsterDamage, 24);
            writer.WriteInt(target.InstanceId);
            writer.WriteFloat(preReductionAmount);
            writer.WriteByte((byte)(optionFlags & 0xFF));
            writer.WriteByte(lethal ? (byte)1 : (byte)0);

            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            _damageSent++;
        }

        public void NoteHostDeath(int hostInstanceId)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (!_broadcast.Contains(hostInstanceId)) return;

            var writer = new NetWriter(NetMessageType.MonsterDeath, 12);
            writer.WriteInt(hostInstanceId);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            _deathsSent++;
        }

        public void BroadcastTeamChange(Entity entity, TeamId newTeam)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (entity == null) return;
            if (!_broadcast.Contains(entity.InstanceId)) return;

            var writer = new NetWriter(NetMessageType.MonsterTeam, 12);
            writer.WriteInt(entity.InstanceId);
            writer.WriteByte((byte)newTeam);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            _teamChangesSent++;
        }

        public void HandleTeamChange(NetReader reader)
        {
            int hostId = reader.ReadInt();
            byte teamId = reader.ReadByte();
            if (!reader.Ok || _mp.IsHost) return;

            _teamChangesRecv++;

            if (!_mirrored.TryGetValue(hostId, out Behaviour_Monster monster) || monster == null) return;

            Entity entity = monster.GetComponent<Entity>();
            if (entity == null) return;

            Team team = Teams.Get((TeamId)teamId);
            if (team == null) return;

            entity.SetTeam(team);
        }

        public void HandleDeath(NetReader reader)
        {
            int hostId = reader.ReadInt();
            if (!reader.Ok || _mp.IsHost) return;

            _deathsRecv++;

            if (!_mirrored.TryGetValue(hostId, out Behaviour_Monster monster) || monster == null) return;

            var unit = monster.GetComponent<Behaviour_Unit>();
            if (unit == null || unit.IsDead) return;

            DMDWithFriends.Patches.DamageAuthorityGate.Applying = true;
            try { unit.Die(); }
            finally { DMDWithFriends.Patches.DamageAuthorityGate.Applying = false; }
        }

        public void Tick(float deltaTime)
        {
            if (!_mp.IsInSession) return;

            if (!_mp.IsHost)
            {
                FlushPending();
                ReportStats(deltaTime);
                return;
            }

            if (!_mp.HasPeer || !RunSystems.IsInsideRun) return;

            _sendTimer += deltaTime;
            if (_sendTimer >= NetConfig.SnapshotInterval)
            {
                _sendTimer = 0f;
                SendPositions();
            }

            ReportStats(deltaTime);
        }

        public void ReportStats(float deltaTime)
        {
            if (!_mp.IsInSession) return;

            _statTimer += deltaTime;
            if (_statTimer < 3f) return;
            _statTimer = 0f;

            if (_mp.IsHost)
            {
                Debug.Log($"[MonsterSync/host] live={EntityManager.Monsters.Count} " +
                          $"tracked={_broadcast.Count} spawnsSent={_spawnsSent} " +
                          $"posPackets={_posPacketsSent} damageSent={_damageSent} " +
                          $"deathsSent={_deathsSent} teamChg={_teamChangesSent}");
            }
            else
            {
                Debug.Log($"[MonsterSync/guest] mirrored={_mirrored.Count} " +
                          $"spawnsRecv={_spawnsRecv} failed={_spawnsFailed} " +
                          $"posPackets={_posPacketsRecv} applied={_posApplied} " +
                          $"orphaned={_posOrphaned} damageRecv={_damageRecv} " +
                          $"dmgOrphaned={_damageOrphaned} deathsRecv={_deathsRecv} " +
                          $"teamChg={_teamChangesRecv} " +
                          $"insideRun={RunSystems.IsInsideRun} " +
                          $"runReadySent={_runReadySent}");
            }
        }

        private void SendPositions()
        {
            IReadOnlyList<Entity> monsters = EntityManager.Monsters;

            _live.Clear();

            if (_posWriter == null) _posWriter = new NetWriter(NetMessageType.MonsterPositions, 1024);

            NetWriter? writer = null;
            int inPacket = 0;

            for (int i = 0; i < monsters.Count; i++)
            {
                Entity e = monsters[i];
                if (e == null) continue;

                _live.Add(e.InstanceId);

                if (!_broadcast.Contains(e.InstanceId)) continue;

                if (writer == null)
                {
                    writer = _posWriter;
                    writer.Reset(NetMessageType.MonsterPositions);
                    writer.WriteByte(0);
                    inPacket = 0;
                }

                Vector2 pos = e.Position;
                writer.WriteInt(e.InstanceId);
                writer.WriteShort(Quantise(pos.x));
                writer.WriteShort(Quantise(pos.y));
                writer.WriteByte(EncodeHeading(e.Heading));
                writer.WriteByte(0);
                inPacket++;

                if (inPacket >= EntriesPerPacket)
                {
                    Flush(writer, inPacket);
                    writer = null;
                }
            }

            if (writer != null) Flush(writer, inPacket);
            else if (_broadcast.Count > 0 && _posPacketsSent == 0)
            {
                Debug.LogWarning($"[MonsterSync] {_broadcast.Count} tracked but no position " +
                                 "packet built -- none matched EntityManager.Monsters");
            }

            _departed.Clear();
            foreach (int id in _broadcast)
            {
                if (!_live.Contains(id)) _departed.Add(id);
            }

            if (_departed.Count > 0)
            {
                var despawn = new NetWriter(NetMessageType.MonsterDespawn, 16 + _departed.Count * 4);
                despawn.WriteUShort((ushort)_departed.Count);
                foreach (int id in _departed)
                {
                    despawn.WriteInt(id);
                    _broadcast.Remove(id);
                }
                _mp.SendRaw(despawn.ToArray(), NetConfig.ChannelControl, reliable: true);
            }
        }

        private void Flush(NetWriter writer, int count)
        {
            byte[] packet = writer.RawBuffer;
            packet[1] = (byte)count;
            _mp.SendRaw(packet, writer.Length, NetConfig.ChannelSnapshot, reliable: false);
            _posPacketsSent++;
        }

        private static short Quantise(float v) => (short)Mathf.Clamp(Mathf.RoundToInt(v * 64f), short.MinValue, short.MaxValue);
        private static float Dequantise(short v) => v / 64f;

        private static byte EncodeHeading(Vector2 h)
        {
            if (h.sqrMagnitude < 0.0001f) return 0;
            float deg = Mathf.Atan2(h.y, h.x) * Mathf.Rad2Deg;
            if (deg < 0f) deg += 360f;
            return (byte)Mathf.Clamp(Mathf.RoundToInt(deg / 360f * 255f), 0, 255);
        }

        private static Vector2 DecodeHeading(byte b)
        {
            float rad = b / 255f * 360f * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
        }

        public void HandleSpawn(NetReader reader)
        {
            int hostId = reader.ReadInt();
            string code = reader.ReadString();
            float x = reader.ReadFloat();
            float y = reader.ReadFloat();

            if (!reader.Ok)
            {
                Debug.LogWarning("[MonsterSync] Malformed MonsterSpawn payload");
                return;
            }

            if (_mp.IsHost) return;

            _spawnsRecv++;
            if (_spawnsRecv <= 5)
            {
                Debug.Log($"[MonsterSync] <- spawn #{_spawnsRecv} id={hostId} '{code}' " +
                          $"at ({x:0.0},{y:0.0}) insideRun={RunSystems.IsInsideRun}");
            }

            if (!RunSystems.IsInsideRun || RunSystems.MonsterSpawner == null)
            {
                _pending.Add(new PendingSpawn(hostId, code, new Vector2(x, y)));
                if (_pending.Count % 25 == 1)
                {
                    Debug.Log($"[MonsterSync] Run not ready; queued {_pending.Count} spawn(s)");
                }
                return;
            }

            SpawnMirrored(hostId, code, new Vector2(x, y));
        }

        private void SpawnMirrored(int hostId, string code, Vector2 pos)
        {
            if (_mirrored.ContainsKey(hostId)) return;

            Behaviour_Monster monster = RunSystems.MonsterSpawner.SpawnMonsterImmediate(
                code, pos, TeamId.Monsters, skipSpawnAnim: true);

            if (monster == null)
            {
                _spawnsFailed++;
                Debug.LogWarning($"[MonsterSync] SpawnMonsterImmediate returned null for " +
                                 $"'{code}' (host id {hostId})");
                return;
            }

            foreach (var ai in monster.GetComponentsInChildren<Controller_Ai>(true))
            {
                ai.enabled = false;
            }

            _mirrored[hostId] = monster;
        }

        public void FlushPending()
        {
            if (_pending.Count == 0) return;

            if (!RunSystems.IsInsideRun || RunSystems.MonsterSpawner == null)
            {
                Debug.LogWarning($"[MonsterSync] FlushPending called but run still not ready " +
                                 $"({_pending.Count} queued)");
                return;
            }

            int n = _pending.Count;
            foreach (PendingSpawn p in _pending)
            {
                SpawnMirrored(p.HostId, p.Code, p.Position);
            }
            _pending.Clear();

            Debug.Log($"[MonsterSync] Flushed {n} queued spawn(s); mirrored={_mirrored.Count}");
        }

        public void HandlePositions(NetReader reader)
        {
            int count = reader.ReadByte();
            if (!reader.Ok || _mp.IsHost) return;

            _posPacketsRecv++;
            if (_posPacketsRecv == 1)
            {
                Debug.Log($"[MonsterSync] First position packet: {count} entries, " +
                          $"mirrored={_mirrored.Count}");
            }

            for (int i = 0; i < count; i++)
            {
                int hostId = reader.ReadInt();
                short qx = reader.ReadShort();
                short qy = reader.ReadShort();
                byte heading = reader.ReadByte();
                reader.ReadByte();
                if (!reader.Ok) return;

                if (!_mirrored.TryGetValue(hostId, out Behaviour_Monster monster))
                {
                    _posOrphaned++;
                    continue;
                }
                if (monster == null)
                {
                    _mirrored.Remove(hostId);
                    continue;
                }

                _posApplied++;

                var pos = new Vector2(Dequantise(qx), Dequantise(qy));

                var unit = monster.GetComponent<Behaviour_Unit>();
                if (unit == null)
                {
                    monster.transform.position = pos;
                    continue;
                }

                if (unit.IsDead) continue;

                float speed = 0f;
                if (_lastPos.TryGetValue(hostId, out Vector2 prev))
                {
                    speed = Vector2.Distance(prev, pos) / Mathf.Max(NetConfig.SnapshotInterval, 0.0001f);
                }
                _lastPos[hostId] = pos;

                bool moving = speed > 0.05f;

                unit.SetPosition(pos);
                Vector2 h = DecodeHeading(heading);
                if (h.sqrMagnitude > 0.0001f) unit.Heading = h;

                var anims = unit.Animations;
                if (anims != null)
                {
                    anims.SetIsWalking(moving);
                    anims.SetMovementSpeed(moving ? speed : 0f);
                }
            }
        }

        public void HandleDamage(NetReader reader)
        {
            int hostId = reader.ReadInt();
            float amount = reader.ReadFloat();
            byte flags = reader.ReadByte();
            bool lethal = reader.ReadByte() != 0;
            if (!reader.Ok || _mp.IsHost) return;

            _damageRecv++;

            if (!_mirrored.TryGetValue(hostId, out Behaviour_Monster monster) || monster == null)
            {
                _damageOrphaned++;
                return;
            }

            var unit = monster.GetComponent<Behaviour_Unit>();
            if (unit == null || unit.IsDead) return;

            var damage = new Damage(amount, null, (Damage.Options)flags);

            DMDWithFriends.Patches.DamageAuthorityGate.Applying = true;
            try
            {
                unit.TakeDamage(ref damage, out float _);
            }
            finally
            {
                DMDWithFriends.Patches.DamageAuthorityGate.Applying = false;
            }

            if (lethal && !unit.IsDead)
            {
                DMDWithFriends.Patches.DamageAuthorityGate.Applying = true;
                try { unit.Die(); }
                finally { DMDWithFriends.Patches.DamageAuthorityGate.Applying = false; }
            }
        }

        public void HandleDespawn(NetReader reader)
        {
            int count = reader.ReadUShort();
            if (!reader.Ok || _mp.IsHost) return;

            for (int i = 0; i < count; i++)
            {
                int hostId = reader.ReadInt();
                if (!reader.Ok) return;

                if (!_mirrored.TryGetValue(hostId, out Behaviour_Monster monster)) continue;
                _mirrored.Remove(hostId);
                _lastPos.Remove(hostId);

                if (monster == null) continue;

                var unit = monster.GetComponent<Behaviour_Unit>();
                if (unit != null && unit.IsDead) continue;

                Entity entity = monster.GetComponent<Entity>();
                if (entity == null || !entity.gameObject.activeSelf) continue;

                entity.Reclaim();
            }
        }
    }
}
