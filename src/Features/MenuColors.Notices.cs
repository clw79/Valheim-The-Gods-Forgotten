using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace TheGodsForgotten
{
    // [InGameColors] Notifications: the game's messages in the accent colour instead of orange-yellow.
    //
    // MessageHud shows them all:
    //  - m_messageText: the small message top left ("You picked up...", "New item x2").
    //  - m_messageCenterText: the big message in the middle ("You can't do that", boss messages).
    //  - unlock messages: "New build piece" / "New item" boxes top left, made from m_unlockMsgPrefab in
    //    MessageHud.UpdateUnlockMsg and kept in the private list m_unlockMessages.
    //  - the "biome found" title (m_biomeMsgInstance, made in MessageHud.UpdateBiomeFound).
    // And the timers under status effects (Hud.m_statusEffectTemplate, copied for each effect by
    // Hud.UpdateStatusEffects), like the orange "4:51" under "No skill drain".
    //
    // Each of their texts gets a GoldGuard (MenuColors.cs): after the game's animations each frame it
    // turns an orange or yellow text colour, colour tags and font colour into the accent. Only gold is
    // changed, so white text stays white.
    internal static partial class MenuColors
    {
        internal static ConfigEntry<bool> NotificationsEnabled;

        private static readonly AccessTools.FieldRef<MessageHud, List<GameObject>> UnlockMessages =
            AccessTools.FieldRefAccess<MessageHud, List<GameObject>>("m_unlockMessages");
        private static readonly AccessTools.FieldRef<MessageHud, GameObject> BiomeMessage =
            AccessTools.FieldRefAccess<MessageHud, GameObject>("m_biomeMsgInstance");

        private static void InitNotices(ConfigFile config)
        {
            NotificationsEnabled = config.Bind(InGameSection, "Notifications", true,
                "Show the game's messages in the accent colour instead of orange and yellow: \"New build piece\" and \"New item\" " +
                "boxes, the messages top left and in the middle of the screen, the biome name when you find one, and the " +
                "timers under status effects (like \"No skill drain\").");
            Plugin.Harmony.PatchAll(typeof(NoticePatches));
        }

        // Gives every text under root a GoldGuard (once; a text that has one is skipped).
        private static void GuardNotice(Transform root)
        {
            if (root == null || !Enabled.Value || !NotificationsEnabled.Value) return;
            foreach (TMP_Text t in root.GetComponentsInChildren<TMP_Text>(true))
                if (t.GetComponent<GoldGuard>() == null) t.gameObject.AddComponent<GoldGuard>().RewriteTags = true;
        }

        [HarmonyPatch]
        private static class NoticePatches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(MessageHud), "Start")]
            private static void MessageStart(MessageHud __instance)
            {
                try
                {
                    if (__instance.m_messageText != null) GuardNotice(__instance.m_messageText.transform);
                    if (__instance.m_messageCenterText != null) GuardNotice(__instance.m_messageCenterText.transform);
                }
                catch (Exception ex) { Plugin.Log.LogError("Notifications: " + ex); }
            }

            // Runs every frame, but only looks at the few unlock boxes on screen (at most 4) and skips
            // texts already guarded, so it costs a handful of component lookups.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(MessageHud), "UpdateUnlockMsg")]
            private static void UnlockUpdate(MessageHud __instance)
            {
                try
                {
                    List<GameObject> list = UnlockMessages(__instance);
                    if (list == null) return;
                    foreach (GameObject go in list)
                        if (go != null && go.GetComponent<NoticeMark>() == null)
                        {
                            go.AddComponent<NoticeMark>();
                            GuardNotice(go.transform);
                        }
                }
                catch (Exception ex) { Plugin.Log.LogError("Notifications: " + ex); }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(MessageHud), "UpdateBiomeFound")]
            private static void BiomeUpdate(MessageHud __instance)
            {
                try
                {
                    GameObject go = BiomeMessage(__instance);
                    if (go != null && go.GetComponent<NoticeMark>() == null)
                    {
                        go.AddComponent<NoticeMark>();
                        GuardNotice(go.transform);
                    }
                }
                catch (Exception ex) { Plugin.Log.LogError("Notifications: " + ex); }
            }

            // The status effect template is copied for each effect, GoldGuards included, so guarding the
            // template once covers them all.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Hud), "Awake")]
            private static void HudAwake(Hud __instance)
            {
                try { if (__instance.m_statusEffectTemplate != null) GuardNotice(__instance.m_statusEffectTemplate); }
                catch (Exception ex) { Plugin.Log.LogError("Notifications: " + ex); }
            }
        }

        // Marks a message box whose texts are already guarded.
        private class NoticeMark : MonoBehaviour { }
    }
}
