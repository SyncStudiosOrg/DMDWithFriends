using System;
using Death.Data;
using Death.Dialogues.Presentation.BubbleDialogue;
using Death.ResourceManagement;
using Death.Run.Behaviours.Entities;
using Death.Run.Behaviours.Players;
using Death.Run.Core.Abilities;
using Death.Run.Core.Systems;
using Death.Run.Systems;
using Death.UserInterface;
using Death.Run.Core;
using HarmonyLib;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public static class RemoteAvatarSpawner
    {
        private static readonly DamageSource RemoteSource =
            new DamageSource("DMDWithFriends - Remote Player", TeamId.Player);

        public static RemoteAvatar? Spawn(string characterCode, Vector2 position, LoadoutSync.Inventory loadout,
                                         string? displayName = null)
        {
            if (string.IsNullOrEmpty(characterCode) || !Database.Characters.Contains(characterCode))
            {
                Debug.LogError($"[RemoteAvatar] Unknown character code '{characterCode}'");
                return null;
            }

            CharacterData data = Database.Characters.Get(characterCode);
            Entity prefab = ResourceManager.Load<Entity>(data.EntityPath);
            if (!prefab)
            {
                Debug.LogError($"[RemoteAvatar] Could not load entity for '{characterCode}'");
                return null;
            }
            
            var holder = new GameObject("DMDWithFriends_RemoteAvatarHolder");
            holder.SetActive(false);

            Entity entity;
            try
            {
                entity = UnityEngine.Object.Instantiate(prefab, holder.transform);

                var behaviourPlayer = entity.GetComponent<Behaviour_Player>();
                if (!behaviourPlayer)
                {
                    Debug.LogError("[RemoteAvatar] Prefab has no Behaviour_Player");
                    UnityEngine.Object.Destroy(holder);
                    return null;
                }

                AccessTools.Field(typeof(Behaviour_Player), "_isPrimaryPlayerInstance")
                    ?.SetValue(behaviourPlayer, false);

                entity.transform.SetParent(null, false);
                entity.transform.position = position;
                entity.gameObject.SetActive(true);
            }
            finally
            {
                UnityEngine.Object.Destroy(holder);
            }

            entity.SetDestroyOnReclaim();
            
            Team avatarTeam = CreatePrivateTeam();
            entity.Init((IDamageSource)RemoteSource, data.BaseStats,
                (IReadOnlyStatModifier)avatarTeam.StatHierarchy.GetPlayerGroup(), avatarTeam);

            var player = entity.GetComponent<Behaviour_Player>();
            
            try
            {
                player.Prepare(data, loadout.Equipment, loadout.Backpack);
                player.Init(loadout.Talents, null);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RemoteAvatar] Prepare/Init failed ({e.Message}); " +
                                 "disabling Behaviour_Player instead.");
                player.enabled = false;
            }

            EnsureCharacterAbilities(entity, data);
            ProgressionSync.InitAvatarTracker(entity.gameObject);
            MultiplayerManager.Instance?.Revivals?.RegisterAvatar(entity.gameObject);
            StripLocalControl(entity);

            bool healthBarTracked = TrackHealthBar(entity);

            var avatar = entity.gameObject.AddComponent<RemoteAvatar>();
            avatar.Bind(entity, characterCode);

            string shown = string.IsNullOrEmpty(displayName) ? characterCode : displayName!;
            
            var unitForPlate = entity.GetComponent<Behaviour_Unit>();
            GameObject? tmpPlate = RemoteNameplateUI.TryCreate(unitForPlate, shown);

            var plate = entity.gameObject.AddComponent<RemoteNameplate>();
            plate.Bind(entity, shown);
            plate.DrawName = tmpPlate == null;
            plate.DrawBar = !healthBarTracked;

            if (tmpPlate != null) avatar.AttachOwnedObject(tmpPlate);

            Debug.Log($"[RemoteAvatar] Spawned '{characterCode}' at {position}");
            return avatar;
        }
        
        private static Team CreatePrivateTeam()
        {
            var team = new Team(TeamId.Player, Database.GlobalStats);
            Debug.Log("[RemoteAvatar] Private Team/StatHierarchy created " +
                      "(boons no longer shared between characters)");
            return team;
        }
        
        private static void EnsureCharacterAbilities(Entity entity, CharacterData data)
        {
            var unit = entity.GetComponent<Behaviour_Unit>();
            if (!unit) return;

            TryAddWeapon(unit, data.StartingWeaponCode, weapon: true);
            TryAddWeapon(unit, data.StartingDashCode, weapon: false);
            
            var codes = new System.Text.StringBuilder();
            foreach (var ability in unit.AbilityManager)
            {
                if (codes.Length > 0) codes.Append(", ");
                codes.Append(ability.Code);
            }
            Debug.Log($"[RemoteAvatar] Abilities: [{codes}]");
        }

        private static void TryAddWeapon(Behaviour_Unit unit, string code, bool weapon)
        {
            if (string.IsNullOrEmpty(code)) return;

            IAbility existing;
            if (unit.AbilityManager.TryGetWithCode(code, out existing) && existing != null) return;

            try
            {
                StatModifier group = weapon
                    ? unit.Team.StatHierarchy.GetPlayerWeapon()
                    : unit.Team.StatHierarchy.GetPlayerDash();

                unit.AbilityManager.Add(
                    Database.Weapon.Get(code).CreateAbility((IAbilityOwner)unit,
                        (IReadOnlyStatModifier)group));

                Debug.Log($"[RemoteAvatar] Added missing ability '{code}'");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RemoteAvatar] Could not add '{code}': {e.Message}");
            }
        }
        
        private static void StripLocalControl(Entity entity)
        {
            foreach (var processor in entity.GetComponentsInChildren<PlayerInputProcessor>(true))
            {
                UnityEngine.Object.Destroy(processor);
            }
            
            foreach (var controller in entity.GetComponentsInChildren<Controller_Player>(true))
            {
                controller.MovementEnabled = false;
                controller.enabled = false;
            }
            
            foreach (var interaction in entity.GetComponentsInChildren<PlayerInteraction>(true))
            {
                interaction.enabled = false;
            }

            foreach (var speaker in entity.GetComponentsInChildren<DialogueSpeaker>(true))
            {
                speaker.enabled = false;
            }
        }
        
        private static bool TrackHealthBar(Entity entity)
        {
            try
            {
                GUIManager gui = RunSystems.Gui;
                if (!gui) return false;  

                IUnitHealthPresenter presenter;
                if (gui.TryGetPresenter<IUnitHealthPresenter>(out presenter) && presenter != null)
                {
                    presenter.Track(entity);
                    Debug.Log("[RemoteAvatar] Health bar tracking enabled");
                    return true;
                }

                Debug.Log("[RemoteAvatar] No IUnitHealthPresenter available");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RemoteAvatar] Could not track health bar: {e.Message}");
            }

            return false;
        }

        public static void Despawn(RemoteAvatar avatar)
        {
            if (!avatar) return;

            var entity = avatar.GetComponent<Entity>();
            if (entity) UnityEngine.Object.Destroy(entity.gameObject);
            else UnityEngine.Object.Destroy(avatar.gameObject);
        }
    }
}
