using System;
using Cysharp.Threading.Tasks;
using Death.Items;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.Behaviours.Instants;
using Death.Run.Behaviours.Objects;
using Death.Run.Behaviours.Players;
using Death.Run.Core;
using Death.Run.Core.Gifts;
using Death.Run.Systems;
using Death.UserInterface;
using DMDWithFriends.Net;
using HarmonyLib;
using UnityEngine;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(Gold), "SetPosition")]
    public static class GoldSpawn
    {
        static void Postfix(Gold __instance) => MultiplayerManager.Instance?.Pickups?.Register(__instance, PickupKind.Gold, __instance.Amount);
    }
    [HarmonyPatch(typeof(PowerUp), "Init")]
    public static class PowerUpSpawn
    {
        static void Postfix(PowerUp __instance, PowerUpData data) => MultiplayerManager.Instance?.Pickups?.Register(__instance, PickupKind.PowerUp, code: data.Code);
    }
    [HarmonyPatch(typeof(ItemPickUp), "Init")]
    public static class ItemSpawn
    {
        static void Postfix(ItemPickUp __instance, Item item) => MultiplayerManager.Instance?.Pickups?.Register(__instance, PickupKind.Item, item: item);
    }
    [HarmonyPatch(typeof(TalentPointPickUp), "Init")]
    public static class TalentSpawn
    {
        static void Postfix(TalentPointPickUp __instance) => MultiplayerManager.Instance?.Pickups?.Register(__instance, PickupKind.TalentPoint);
    }
    [HarmonyPatch(typeof(LevelPickUp), "Init")]
    public static class ChestSpawn
    {
        static void Postfix(LevelPickUp __instance) => MultiplayerManager.Instance?.Pickups?.Register(__instance, PickupKind.Chest);
    }
    [HarmonyPatch(typeof(GoldSpawner), "Spawn")]
    public static class GuestGoldSpawn
    {
        static bool Prefix() => MultiplayerManager.Instance?.Pickups?.CanSpawn ?? true;
    }
    [HarmonyPatch(typeof(PowerUpSpawner), "Spawn")]
    public static class GuestPowerUpSpawn
    {
        static bool Prefix() => MultiplayerManager.Instance?.Pickups?.CanSpawn ?? true;
    }
    [HarmonyPatch(typeof(System_XpDropper), "SpawnChest")]
    public static class GuestChestSpawn
    {
        static bool Prefix() => MultiplayerManager.Instance?.Pickups?.CanSpawn ?? true;
    }
    [HarmonyPatch(typeof(System_TalentPointDropper), "DropTalentPoints")]
    public static class SharedTalentDrop
    {
        static bool Prefix(int points, Vector2 pos, TalentPointPickUp ____pickUpFab, UIConfig ____uiConfig)
        {
            var sync = MultiplayerManager.Instance?.Pickups;
            if (sync == null || !sync.Active) return true;
            if (sync.CanSpawn)
                for (int i = 0; i < Math.Min(points, 36); i++)
                    UnityEngine.Object.Instantiate(____pickUpFab).Init(pos, ____uiConfig.MapIcon_TalentPoint, null);
            return false;
        }
    }
    [HarmonyPatch(typeof(ItemSpawner), "DropItem")]
    public static class GuestItemDrop
    {
        static void Prefix(Vector2 pos, Item item) => MultiplayerManager.Instance?.Pickups?.RequestDrop(item, pos);
    }
    [HarmonyPatch(typeof(Interactable), "Interact")]
    public static class PickupInteract
    {
        static bool Prefix(Interactable __instance, Behaviour_Player player) =>
            MultiplayerManager.Instance?.Pickups?.Interact(__instance, player) ?? true;
    }
    [HarmonyPatch(typeof(PowerUp), "Consume")]
    public static class PowerUpConsume
    {
        static bool Prefix(PowerUp __instance, Behaviour_Player player) =>
            MultiplayerManager.Instance?.Pickups?.Consume(__instance, player) ?? true;
    }
    [HarmonyPatch(typeof(Behaviour_GoldCollector), "FixedUpdate")]
    public static class GuestGoldCollect
    {
        static bool Prefix() => MultiplayerManager.Instance?.Pickups?.CanSpawn ?? true;
    }
    [HarmonyPatch(typeof(Behaviour_PowerUpCollector), "FixedUpdate")]
    public static class GuestPowerUpCollect
    {
        static bool Prefix() => MultiplayerManager.Instance?.Pickups?.CanSpawn ?? true;
    }
    [HarmonyPatch(typeof(System_PlayerManager), "OnGoldCollected")]
    public static class SharedGoldAward
    {
        static bool Prefix() => !(MultiplayerManager.Instance?.Pickups?.Active ?? false);
    }
    [HarmonyPatch(typeof(Instant_GainLevels), "PerformImplAsync")]
    public static class PersonalPowerUpLevels
    {
        static bool Prefix(Instant_GainLevels __instance, IInstantSource source, Behaviour_Player player, ref UniTask __result)
        {
            if (!(MultiplayerManager.Instance?.Pickups?.RouteGlobalInstant(source, player, "Levels", __instance.Levels) ?? false)) return true;
            __result = UniTask.CompletedTask; return false;
        }
    }
    [HarmonyPatch(typeof(Instant_ModifyGold), "PerformImplAsync")]
    public static class PersonalPowerUpGold
    {
        static bool Prefix(Instant_ModifyGold __instance, IInstantSource source, Behaviour_Player player, ref UniTask __result)
        {
            if (!(MultiplayerManager.Instance?.Pickups?.RouteGlobalInstant(source, player, "Gold", __instance.Amount) ?? false)) return true;
            __result = UniTask.CompletedTask; return false;
        }
    }

    [HarmonyPatch(typeof(Instant_GainGift), "PerformImplAsync")]
    public static class GiftPowerUpAttempt
    {
        static void Prefix(IInstantSource source) => MultiplayerManager.Instance?.Pickups?.BeginGiftAttempt(source);
    }
    [HarmonyPatch(typeof(GiftManager), "CurseDodgeChance", MethodType.Getter)]
    public static class ReplicatedGiftDodge
    {
        static bool Prefix(ref float __result)
        {
            if (!(MultiplayerManager.Instance?.Pickups?.ReplayingGift ?? false)) return true;
            __result = 0f; return false;
        }
    }
}
